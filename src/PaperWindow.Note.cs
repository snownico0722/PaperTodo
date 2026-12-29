using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PaperTodo.Plugin;

namespace PaperTodo;

public sealed partial class PaperWindow
{
    internal const int NoteTextMaxLength = 100000;
    private const int WindowsErrorNoAssociation = 1155;
    internal void RefreshNoteForExternalChange()
    {
        if (_paper.Type == PaperTypes.Note)
        {
            RefreshCurrentPaperBodyFromModel();
        }
    }

    private int BeginNotePresenterSession()
    {
        CancelNotePresenterDeferredWork();
        _cancelNotePresenterInteractions = null;
        _showNotePreview = null;
        _notePreviewContextMenu = null;
        return ++_notePresenterGeneration;
    }

    private bool IsCurrentNotePresenter(int presenterGeneration, MarkdownTextBox box)
    {
        return presenterGeneration == _notePresenterGeneration &&
            ReferenceEquals(_noteBox, box) &&
            _windowLifecycle == PaperWindowLifecycleState.Alive &&
            !IsClosed;
    }

    private bool IsCurrentNoteDeferredWork(
        int presenterGeneration,
        int deferredWorkGeneration,
        MarkdownTextBox box)
    {
        return deferredWorkGeneration == _noteDeferredWorkGeneration &&
            IsCurrentNotePresenter(presenterGeneration, box);
    }

    // Window lifecycle code calls this before hiding/closing so queued focus/image work from
    // the old interaction cannot run against a later presenter generation.
    private void CancelNotePresenterDeferredWork()
    {
        _markdownBodySession?.CancelPresenterDeferredWork();
    }

    internal void UpdateNoteLineSpacing() => _noteBox?.RefreshTypography();

    public void UpdateMarkdownRenderMode()
    {
        if (_paper.Type == PaperTypes.Note && _noteBox != null)
        {
            var mode = _controller.State.MarkdownRenderMode;
            TraceNoteRender($"UpdateMarkdownRenderMode mode={mode}");
            _noteBox.SetMarkdownRenderMode(mode);
        }
        InvalidateEdgeCapsulePreviewContent();
    }

    public void UpdateImageReferenceTextMode()
    {
        if (_paper.Type == PaperTypes.Note && _noteBox != null)
        {
            _noteBox.SetImageReferenceTextMode(_controller.State.ImageReferenceTextMode);
        }
    }

    public void UpdateMarkdownEditAnimation()
    {
        if (_paper.Type == PaperTypes.Note && _noteBox != null)
        {
            _noteBox.SetMarkdownEditAnimationEnabled(
                _controller.State.MarkdownEditAnimationEnabled);
        }
    }


    internal void FocusNewNoteFromShortcut()
    {
        if (_noteBox is not { } box) return;
        var hosted = IsWorkbenchHosted;
        if (!hosted && !ShowActivated) return;
        var host = InteractionWindow;
        var previousFocus = Keyboard.FocusedElement;
        var presenter = _notePresenterGeneration;
        var deferred = _noteDeferredWorkGeneration;

        // Loaded reapplies the taskbar styles and can clear focus, putting the editor
        // back in read-only preview. Enter edit mode after that work, before typing.
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsCurrentNoteDeferredWork(presenter, deferred, box) || hosted != IsWorkbenchHosted ||
                _advancedInteractionLocked || IsExperimentalPassive || box.IsKeyboardFocusWithin)
                return;

            if (hosted)
            {
                // The desktop HWND is hidden while its body belongs to the desk. Never
                // activate it, and don't steal focus back after a newer user action.
                if (ReferenceEquals(host, InteractionWindow) && host.IsActive && box.IsVisible &&
                    ReferenceEquals(previousFocus, Keyboard.FocusedElement))
                    _markdownBodySession?.FocusEditor?.Invoke();
                return;
            }

            if (!IsVisible || _paper.IsCollapsed || _controller.FullscreenAvoidanceWindowFor(this) != IntPtr.Zero)
                return;
            if (TryActivateAfterCapsuleInteraction() && IsCurrentNoteDeferredWork(presenter, deferred, box))
                _markdownBodySession?.FocusEditor?.Invoke();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ExitNoteEditor()
    {
        if (_paper.Type != PaperTypes.Note || _noteBox == null)
        {
            return;
        }

        if (_noteBox.ContextMenu?.IsOpen == true)
        {
            return;
        }

        Keyboard.ClearFocus();
        _showNotePreview?.Invoke();
    }


    private UIElement BuildNoteBody()
    {
        var presenterGeneration = BeginNotePresenterSession();
        var host = new Grid();

        var box = new MarkdownTextBox
        {
            MaxLength = NoteTextMaxLength,
            Text = _paper.Content ?? "",
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            FontFamily = NoteTypography.EditorFontFamily,
            FontSize = NoteTypography.FontSize,
            FontStyle = NoteTypography.FontStyle,
            FontWeight = NoteTypography.FontWeight,
            FontStretch = NoteTypography.FontStretch,
            Language = NoteTypography.Language,
            Margin = NoteTypography.ContentPadding,
            FocusVisualStyle = null
        };
        box.SetMarkdownRenderMode(_controller.State.MarkdownRenderMode);
        _noteBox = box;
        AttachWorkbenchNoteTransfer(box);
        box.ImageContextMenuFactory = CreateContextMenu;
        box.SetImageReferenceTextMode(_controller.State.ImageReferenceTextMode);
        box.SetMarkdownEditAnimationEnabled(_controller.State.MarkdownEditAnimationEnabled);
        box.SetTextZoom(CurrentTextZoom());
        box.ConfigureNoteImages(_paper.Id, _controller.ImageStore);
        _noteContentDirty = box.Document.TextLength != (_paper.Content?.Length ?? 0);
        _liveIsScriptCapsule = IsScriptCapsuleDocument(box);
        box.ImageImportFailed += ShowNoteImageImportFailure;
        box.PasteRejected += ShowNotePasteRejected;
        // New MarkdownTextBox defaults to rendering images; re-apply hide/collapse/minimize policy.
        SyncNoteImagePresentationState();

        host.Children.Add(box);
        var isPreviewing = false;
        var isEnteringEditorFromPreview = false;
        var isInteractingWithImage = false;
        var isOpeningImagePicker = false;
        int? pendingImageReferenceOffset = null;
        string? pendingImageId = null;
        Point? imageDragOrigin = null;
        var editorEntryGeneration = 0;
        var imageInteractionGeneration = 0;
        int previewSelectionStart = 0;
        int previewSelectionLength = 0;
        int previewSelectionSnapshotLength = -1; // -1 表示无有效快照

        bool IsCurrentPresenter()
        {
            return IsCurrentNotePresenter(presenterGeneration, box);
        }

        _cancelNotePresenterInteractions = () =>
        {
            if (!IsCurrentPresenter())
            {
                return;
            }

            editorEntryGeneration++;
            imageInteractionGeneration++;
            isEnteringEditorFromPreview = false;
            isInteractingWithImage = false;
            pendingImageReferenceOffset = null;
            pendingImageId = null;
            imageDragOrigin = null;
        };

        var editorMenu = CreateContextMenu();
        editorMenu.Items.Add(MenuHeader(Strings.Get("MenuFormat")));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuBold"), (_, _) => box.WrapSelection("**", "**")));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuItalic"), (_, _) => box.WrapSelection("*", "*")));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuStrikethrough"), (_, _) => box.WrapSelection("~~", "~~")));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuHeading"), (_, _) => box.InsertLinePrefix("# ")));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuQuote"), (_, _) => box.InsertLinePrefix("> ")));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuList"), (_, _) => box.InsertLinePrefix("- ")));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuCodeBlock"), (_, _) => box.WrapSelection("```\n", "\n```")));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuInsertLink"), (_, _) => box.InsertMarkdownLink()));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuInsertImage"), (_, _) =>
        {
            isOpeningImagePicker = true;
            try
            {
                ShowEditor(focus: false);
                var imagePaths = SelectImagesFromFilePicker();
                if (imagePaths.Length == 0 || !IsCurrentPresenter())
                {
                    return;
                }

                // The modal picker can run deactivation/focus callbacks before returning.
                // Reassert edit mode only after confirming this presenter is still current.
                ShowEditor(focus: false);
                InsertImageFiles(box, imagePaths);
            }
            finally
            {
                isOpeningImagePicker = false;
                ShowEditor();
            }
        }));
        editorMenu.Items.Add(MenuSeparator());
        editorMenu.Items.Add(MenuHeader(Strings.Get("MenuText")));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuCopy"), (_, _) => box.Copy()));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuPaste"), (_, _) => box.Paste()));
        editorMenu.Items.Add(MenuItem(Strings.Get("MenuSelectAll"), (_, _) => box.SelectAll()));

        _notePreviewContextMenu = BuildPaperContextMenu();
        void ShowPreview()
        {
            if (!IsCurrentPresenter())
            {
                return;
            }

            var alreadyPreviewing = isPreviewing && box.IsPreviewMode;
            TraceNoteRender($"ShowPreview before isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode} already={alreadyPreviewing}");
            if (!alreadyPreviewing)
            {
                // 离开编辑态进预览前快照文本选区:预览态仍塌陷以保持视觉干净(不高亮),
                // 点回正文且落点在快照范围内时恢复选区,避免“选中→失焦→点回”后选区被清空。
                previewSelectionStart = box.SelectionStart;
                previewSelectionLength = box.SelectionLength;
                previewSelectionSnapshotLength = box.Document.TextLength;
            }
            box.ClearImageSelection();
            box.SelectionLength = 0;

            if (!alreadyPreviewing)
            {
                box.SetPreviewMode(true);
                box.ContextMenu = _notePreviewContextMenu ??= BuildPaperContextMenu();
                isPreviewing = true;
                // Focus can be cleared by the caller before preview mode is entered. Defer the
                // decision until WPF has finished the current focus transition, then park focus
                // on the active window only when no child control has claimed it. The standalone
                // find Popup does not contribute to the owner's IsKeyboardFocusWithin, so check
                // it separately to keep the window-level ESC fallback from stealing search input.
                var deferredWorkGeneration = _noteDeferredWorkGeneration;
                Dispatcher.BeginInvoke(
                    (Action)(() =>
                    {
                        if (!IsCurrentNoteDeferredWork(
                                presenterGeneration,
                                deferredWorkGeneration,
                                box))
                        {
                            return;
                        }

                        if (isPreviewing &&
                            InteractionWindow.IsActive &&
                            !IsKeyboardFocusWithin &&
                            _findHost?.IsKeyboardFocusWithin != true &&
                            !IsPaperContextMenuInteractionActive)
                        {
                            Focus();
                        }
                    }),
                    System.Windows.Threading.DispatcherPriority.Input);
            }
            TraceNoteRender($"ShowPreview after isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode} already={alreadyPreviewing}");
        }

        _showNotePreview = ShowPreview;
        RequireMarkdownBodySession().FocusEditor = () =>
        {
            ShowEditor(focus: false);
            box.TextArea.Focus();
        };

        void ShowEditor(bool focus = true)
        {
            if (!IsCurrentPresenter())
            {
                return;
            }

            TraceNoteRender($"ShowEditor before focus={focus} isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode}");

            box.SetPreviewMode(false);
            box.ContextMenu = editorMenu;
            isPreviewing = false;

            if (focus && !box.IsKeyboardFocusWithin)
            {
                box.Focus();
            }
            TraceNoteRender($"ShowEditor after focus={focus} isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode} focused={box.IsKeyboardFocusWithin}");
        }

        void ShowEditorAtPreviewPoint(
            Point previewPoint,
            DependencyObject? originalSource = null,
            bool selectImage = true,
            bool fromMouseClick = true)
        {
            if (!IsCurrentPresenter())
            {
                return;
            }

            var entryGeneration = ++editorEntryGeneration;
            TraceNoteRender($"ShowEditorAtPreviewPoint x={previewPoint.X:F1} y={previewPoint.Y:F1}");
            var hasImageSelection = false;
            var imageReferenceOffset = 0;
            var imageId = "";
            var hasImageCaret = false;
            var caretIndex = 0;
            if (selectImage)
            {
                hasImageSelection = box.TryGetImageReferenceFromSource(
                    originalSource,
                    out imageReferenceOffset,
                    out imageId);
                if (!hasImageSelection)
                {
                    hasImageSelection = box.TryGetImageReferenceFromPoint(
                        previewPoint,
                        out imageReferenceOffset,
                        out imageId);
                }
            }
            else
            {
                hasImageCaret = box.TryGetImageCaretFromSource(originalSource, out caretIndex);
                if (!hasImageCaret)
                {
                    hasImageCaret = box.TryGetImageCaretFromPoint(previewPoint, out caretIndex);
                }
            }
            var hasPreviewPosition = hasImageSelection || hasImageCaret;
            if (!hasPreviewPosition)
            {
                hasPreviewPosition = box.TryGetCharacterIndexFromPoint(previewPoint, out caretIndex);
            }

            isEnteringEditorFromPreview = true;
            ShowEditor(focus: false);

            if (!box.IsKeyboardFocusWithin)
            {
                box.Focus();
            }

            if (hasImageSelection)
            {
                if (IsWorkbenchHosted && fromMouseClick) imageDragOrigin = previewPoint;
                MarkImageInteraction();
                pendingImageReferenceOffset = imageReferenceOffset;
                pendingImageId = imageId;
                box.SelectImageReference(imageReferenceOffset, imageId);
            }
            else if (hasImageCaret)
            {
                box.ClearImageSelection();
                box.PlaceCaretAfterImage(caretIndex);
            }
            else if (hasPreviewPosition)
            {
                box.ClearImageSelection();
                var targetOffset = Math.Clamp(caretIndex, 0, box.Document.TextLength);
                var snapshotEnd = previewSelectionStart + previewSelectionLength;
                var clickInSnapshotSelection =
                    fromMouseClick &&
                    previewSelectionLength > 0 &&
                    previewSelectionSnapshotLength == box.Document.TextLength &&
                    snapshotEnd <= box.Document.TextLength &&
                    targetOffset >= previewSelectionStart &&
                    targetOffset <= snapshotEnd;
                if (clickInSnapshotSelection)
                {
                    // 点回正文且落点在上次选区内:恢复整段选区(caret 落选区末端),不再塌陷。
                    box.Select(previewSelectionStart, previewSelectionLength);
                }
                else
                {
                    box.CaretIndex = targetOffset;
                    box.SelectionLength = 0;
                }
            }
            TraceNoteRender($"ShowEditorAtPreviewPoint after hasPosition={hasPreviewPosition} caret={box.CaretIndex}");
            var deferredWorkGeneration = _noteDeferredWorkGeneration;
            Dispatcher.BeginInvoke(
                (Action)(() =>
                {
                    if (!IsCurrentNoteDeferredWork(
                            presenterGeneration,
                            deferredWorkGeneration,
                            box) ||
                        entryGeneration != editorEntryGeneration)
                    {
                        return;
                    }

                    isEnteringEditorFromPreview = false;
                    TraceNoteRender($"ShowEditorAtPreviewPoint release focused={box.IsKeyboardFocusWithin} isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode}");
                }),
                System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        void MarkImageInteraction()
        {
            imageInteractionGeneration++;
            isInteractingWithImage = true;
        }

        void FinishImageInteraction(int referenceOffset, string imageId)
        {
            if (!IsCurrentPresenter())
            {
                return;
            }

            if (isPreviewing)
            {
                ShowEditor(focus: false);
            }

            if (!box.IsKeyboardFocusWithin)
            {
                box.Focus();
            }
            box.SelectImageReference(referenceOffset, imageId);

            var finishingInteractionGeneration = imageInteractionGeneration;
            var deferredWorkGeneration = _noteDeferredWorkGeneration;
            Dispatcher.BeginInvoke(
                (Action)(() =>
                {
                    if (!IsCurrentNoteDeferredWork(
                            presenterGeneration,
                            deferredWorkGeneration,
                            box) ||
                        finishingInteractionGeneration != imageInteractionGeneration)
                    {
                        return;
                    }

                    if (isPreviewing)
                    {
                        ShowEditor(focus: false);
                    }
                    if (!box.IsKeyboardFocusWithin)
                    {
                        box.Focus();
                    }

                    box.SelectImageReference(referenceOffset, imageId);
                    pendingImageReferenceOffset = null;
                    pendingImageId = null;
                    isInteractingWithImage = false;
                }),
                System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        bool TrySelectImage(Point point, DependencyObject? originalSource)
        {
            if (!IsCurrentPresenter())
            {
                return false;
            }

            var hasImageReference = box.TryGetImageReferenceFromSource(
                originalSource,
                out var referenceOffset,
                out var imageId);
            if (!hasImageReference)
            {
                hasImageReference = box.TryGetImageReferenceFromPoint(
                    point,
                    out referenceOffset,
                    out imageId);
            }

            if (!hasImageReference)
            {
                return false;
            }

            MarkImageInteraction();
            pendingImageReferenceOffset = referenceOffset;
            pendingImageId = imageId;
            if (IsWorkbenchHosted) imageDragOrigin = point;
            if (!box.IsKeyboardFocusWithin)
            {
                box.Focus();
            }
            box.SelectImageReference(referenceOffset, imageId);
            return true;
        }

        bool TryPlaceCaretOnImageForDrop(Point point, DependencyObject? originalSource)
        {
            if (!IsCurrentPresenter())
            {
                return false;
            }

            var hasImageCaret = box.TryGetImageCaretFromSource(originalSource, out var caretIndex);
            if (!hasImageCaret)
            {
                hasImageCaret = box.TryGetImageCaretFromPoint(point, out caretIndex);
            }

            if (!hasImageCaret)
            {
                return false;
            }

            if (!box.IsKeyboardFocusWithin)
            {
                box.Focus();
            }
            box.ClearImageSelection();
            box.PlaceCaretAfterImage(caretIndex);

            return true;
        }

        box.AllowDrop = true;
        box.PreviewDragOver += (_, e) =>
        {
            if (!box.CanInsertImagesFromDataObject(e.Data))
            {
                if (!isPreviewing || !MarkdownTextBox.HasTextDropData(e.Data))
                {
                    return;
                }

                e.Effects = MarkdownTextBox.ResolveTextDropEffect(e);
                e.Handled = e.Effects != DragDropEffects.None;
                return;
            }

            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        box.PreviewDrop += (_, e) =>
        {
            if (!box.CanInsertImagesFromDataObject(e.Data))
            {
                if (!MarkdownTextBox.HasTextDropData(e.Data))
                {
                    return;
                }
                if (!box.ValidateTextDrop(e.Data))
                {
                    e.Effects = DragDropEffects.None;
                    e.Handled = true;
                    return;
                }
                if (isPreviewing)
                {
                    ShowEditorAtPreviewPoint(
                        e.GetPosition(box),
                        e.OriginalSource as DependencyObject,
                        selectImage: false);
                }
                // Once edit mode is active, AvalonEdit still owns text insertion, move/copy
                // semantics and undo grouping. Leave the Drop event unhandled here.
                return;
            }

            var point = e.GetPosition(box);
            if (isPreviewing)
            {
                ShowEditorAtPreviewPoint(
                    point,
                    e.OriginalSource as DependencyObject,
                    selectImage: false,
                    fromMouseClick: false);
            }
            else if (!TryPlaceCaretOnImageForDrop(point, e.OriginalSource as DependencyObject) &&
                     box.TryGetCharacterIndexFromPoint(point, out var dropCaret))
            {
                box.CaretIndex = dropCaret;
                box.Select(dropCaret, 0);
            }

            box.TryInsertImagesFromDataObject(e.Data);
            e.Handled = true;
        };

        static void OpenMarkdownLink(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url)
                {
                    UseShellExecute = true
                });
            }
            catch
            {
                // Link opening is optional; the note should never crash because a URL handler failed.
            }
        }

        box.TextChanged += (_, _) =>
        {
            if (_applyingExternalNoteChange)
            {
                return;
            }

            _noteContentDirty = true;
            InvalidateEdgeCapsulePreviewContent();
            var wasScriptCapsule = _liveIsScriptCapsule;
            var isScriptCapsule = IsScriptCapsuleDocument(box);
            _liveIsScriptCapsule = isScriptCapsule;
            if (wasScriptCapsule != isScriptCapsule)
            {
                RefreshCapsuleLabel();
                RefreshPaperContextMenus();
                _controller.RefreshTodoRowsForLinkedPaper(_paper.Id);
            }
            _controller.MarkDirty();
        };

        box.PreviewKeyDown += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
            {
                return;
            }

            if (e.Key == Key.B)
            {
                box.WrapSelection("**", "**");
                e.Handled = true;
            }
            else if (e.Key == Key.I)
            {
                box.WrapSelection("*", "*");
                e.Handled = true;
            }
            else if (e.Key == Key.K)
            {
                box.InsertMarkdownLink();
                e.Handled = true;
            }
        };

#if DEBUG
        box.GotKeyboardFocus += (_, _) =>
        {
            TraceNoteRender($"GotKeyboardFocus isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode}");
        };
#endif

        box.LostKeyboardFocus += (_, _) =>
        {
            if (box.ContextMenu != null && box.ContextMenu.IsOpen)
            {
                TraceNoteRender("LostKeyboardFocus ignored: context menu open");
                return;
            }
            if (box.IsImageContextMenuOpen)
            {
                TraceNoteRender("LostKeyboardFocus ignored: image context menu open");
                return;
            }
            if (isEnteringEditorFromPreview)
            {
                TraceNoteRender($"LostKeyboardFocus ignored: entering editor isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode}");
                return;
            }
            if (isOpeningImagePicker)
            {
                TraceNoteRender("LostKeyboardFocus ignored: image picker open");
                return;
            }
            if (isInteractingWithImage)
            {
                TraceNoteRender($"LostKeyboardFocus ignored: image interaction isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode}");
                return;
            }
            TraceNoteRender($"LostKeyboardFocus isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode}");
            ShowPreview();
        };

        box.ImageContextMenuClosed += () =>
        {
            // The image menu steals keyboard focus while open. WPF restores focus
            // asynchronously after Closed, so defer the decision: if focus hasn't
            // come back but the window is still active (menu item clicked / Esc),
            // hand focus back to the editor; only fall back to preview when the
            // user actually left the window.
            var deferredWorkGeneration = _noteDeferredWorkGeneration;
            Dispatcher.BeginInvoke(
                (Action)(() =>
                {
                    if (!IsCurrentNoteDeferredWork(
                            presenterGeneration,
                            deferredWorkGeneration,
                            box))
                    {
                        return;
                    }

                    if (isPreviewing || box.IsKeyboardFocusWithin)
                    {
                        return;
                    }
                    if (InteractionWindow.IsActive)
                    {
                        TraceNoteRender("ImageContextMenuClosed: refocus editor");
                        box.Focus();
                    }
                    else
                    {
                        TraceNoteRender("ImageContextMenuClosed: window inactive -> ShowPreview");
                        ShowPreview();
                    }
                }),
                System.Windows.Threading.DispatcherPriority.Background);
        };

        MouseButtonEventHandler noteMouseDown = (_, e) =>
        {
            if (box.RenderedTaskCheckBoxMouseDownHandled)
            {
                TraceNoteRender($"PreviewMouseLeftButtonDown ignored: rendered task checkbox isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode}");
                return;
            }

            if (IsScrollBarInteractionSource(e.OriginalSource as DependencyObject, box))
            {
                TraceNoteRender($"PreviewMouseLeftButtonDown ignored: scrollbar isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode}");
                return;
            }

            var textViewPoint = e.GetPosition(box.TextArea.TextView);
            var point = e.GetPosition(box);
            var originalSource = e.OriginalSource as DependencyObject;
            imageInteractionGeneration++;
            pendingImageReferenceOffset = null;
            pendingImageId = null;
            imageDragOrigin = null;
            isInteractingWithImage = false;
            TraceNoteRender($"PreviewMouseLeftButtonDown isPreviewing={isPreviewing} boxPreview={box.IsPreviewMode} handled={e.Handled}");
            if (!isPreviewing)
            {
                if (TrySelectImage(point, originalSource))
                {
                    e.Handled = true;
                    return;
                }

                box.ClearImageSelection();
                if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
                    box.TryGetOpenableLinkFromTextViewPoint(textViewPoint, out var editUrl))
                {
                    OpenMarkdownLink(editUrl);
                    e.Handled = true;
                    return;
                }

                // 普通文本点击交给 AvalonEdit 落光标。按下（隧道阶段，早于 AvalonEdit）先按当前布局
                // 冻结控制符显灵，避免落点触发 reveal 重排后，同一点在手势内命中两处偏移而被误判为拖选。
                box.BeginCaretRevealGesture();
                return;
            }

            if (box.TryGetOpenableLinkFromTextViewPoint(textViewPoint, out var url))
            {
                OpenMarkdownLink(url);
                e.Handled = true;
                return;
            }

            // 点入编辑前先冻结：快照为按下瞬间的显灵值（预览态为 None），ShowEditorAtPreviewPoint
            // 内 SetPreviewMode(false) 的重排、落光标触发的 reveal 事件均保持在冻结布局上，
            // 松开后再由 up 收尾按最终光标显灵一次。
            box.BeginCaretRevealGesture();
            // 本分支按下事件已置 Handled，AvalonEdit 不再建立捕获；显式捕获以保证手势收尾（up/丢捕获）必达。
            box.CaptureMouse();
            ShowEditorAtPreviewPoint(point, originalSource);
            e.Handled = true;
        };
        box.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, noteMouseDown, true);
        box.AddHandler(
            UIElement.MouseLeftButtonUpEvent,
            new MouseButtonEventHandler((_, e) =>
            {
                // 手势结束（bubble 阶段晚于 AvalonEdit 内部 TextArea 的 up 处理），恢复显灵跟随光标。
                box.EndCaretRevealGesture();
                imageDragOrigin = null;

                if (!pendingImageReferenceOffset.HasValue ||
                    string.IsNullOrWhiteSpace(pendingImageId))
                {
                    return;
                }

                FinishImageInteraction(
                    pendingImageReferenceOffset.Value,
                    pendingImageId);
                e.Handled = true;
            }),
            true);

        // 鼠标捕获真正释放且不会再有 Up 送达（拖出窗口/中途失活）时兜底结束手势；
        // 捕获若被 AvalonEdit 转到其内部 TextArea（Mouse.Captured != null）则保持，交给 up 收尾。
        box.AddHandler(
            UIElement.LostMouseCaptureEvent,
            new MouseEventHandler((_, _) =>
            {
                if (box.IsCaretRevealGestureActive && Mouse.Captured == null)
                {
                    box.EndCaretRevealGesture();
                }
            }),
            true);

        // AvalonEdit may handle internal pointer events, so listen in the preview
        // phase and opt in to handled events for rendered images.
        box.AddHandler(UIElement.PreviewMouseMoveEvent, new MouseEventHandler((_, e) =>
        {
            // A rendered note image can be dragged onto the workbench (or another
            // note) as a bitmap. Keep a normal click selecting the image; only a
            // real drag starts an external data transfer, leaving the note intact.
            if (IsWorkbenchHosted && imageDragOrigin is { } origin &&
                pendingImageId is { Length: > 0 } imageId &&
                e.LeftButton == MouseButtonState.Pressed &&
                (e.GetPosition(box) - origin).LengthSquared >=
                SystemParameters.MinimumHorizontalDragDistance * SystemParameters.MinimumHorizontalDragDistance)
            {
                imageDragOrigin = null;
                var bitmap = _controller.ImageStore.GetBitmapSourceForClipboard(imageId);
                if (bitmap != null)
                {
                    box.EndCaretRevealGesture();
                    pendingImageReferenceOffset = null;
                    pendingImageId = null;
                    isInteractingWithImage = false;
                    DragDrop.DoDragDrop(box, new DataObject(DataFormats.Bitmap, bitmap), DragDropEffects.Copy);
                    e.Handled = true;
                    return;
                }
            }
            if (e.LeftButton != MouseButtonState.Pressed) imageDragOrigin = null;
        }), true);

        box.MouseMove += (sender, e) =>
        {
            if (!isPreviewing &&
                (Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
            {
                box.SetInteractionCursor(Cursors.IBeam);
                return;
            }

            var isOverLink = box.TryGetOpenableLinkFromTextViewPointFast(
                e.GetPosition(box.TextArea.TextView),
                out _);
            if (isPreviewing)
            {
                box.SetInteractionCursor(isOverLink ? Cursors.Hand : Cursors.Arrow);
            }
            else
            {
                box.SetInteractionCursor(isOverLink ? Cursors.Hand : Cursors.IBeam);
            }
        };

        box.MouseLeave += (_, _) =>
        {
            box.SetInteractionCursor(isPreviewing ? Cursors.Arrow : Cursors.IBeam);
        };

        editorMenu.Closed += (_, _) =>
        {
            if (!isOpeningImagePicker &&
                !isPreviewing &&
                !box.IsFocused &&
                !box.IsKeyboardFocusWithin)
            {
                ShowPreview();
            }
        };

        if (box.IsFocused || string.IsNullOrEmpty(box.Text))
        {
            ShowEditor();
        }
        else
        {
            ShowPreview();
        }

        return host;
    }

    private string[] SelectImagesFromFilePicker()
    {
        var dialog = new OpenFileDialog
        {
            Filter = Strings.Get("ImageFileDialogFilter"),
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(InteractionWindow) != true)
        {
            return Array.Empty<string>();
        }

        return dialog.FileNames;
    }

    private void InsertImageFiles(MarkdownTextBox box, IEnumerable<string> paths)
    {
        try
        {
            box.InsertImagesFromFiles(paths);
        }
        catch (Exception ex)
        {
            ShowNoteImageImportFailure(ex);
        }
    }

    private void ShowNoteImageImportFailure(Exception ex)
    {
        PaperNoticeDialog.Show(
            InteractionWindow,
            Strings.Get("ImageImportFailureTitle"),
            Strings.Format("ImageImportFailureMessage", ex.Message));
    }

    private void ShowNotePasteRejected()
    {
        PaperNoticeDialog.Show(
            InteractionWindow,
            Strings.Get("NotePasteRejectedTitle"),
            Strings.Get("NotePasteRejectedMessage"));
    }


    public void UpdateTextZoom()
    {
        if (_paper.Type != PaperTypes.Note ||
            !BodySupports(PaperBodyCapabilities.TextZoom))
        {
            return;
        }

        var zoom = CurrentTextZoom();
        if (_noteBox != null)
        {
            // zoom 是字号变化,SetTextZoom 改 box.FontSize 后由 WPF 触发整树重绘,
            // MarkdownSemanticPresentation 的字体缩放逻辑会自动跟随。
            _noteBox.SetTextZoom(zoom);
        }
        else
        {
            NotifyCurrentPaperBodyTypographyChanged();
        }

        RefreshPaperBottomBar();
    }

    private double CurrentTextZoom()
    {
        return Math.Clamp(_paper.TextZoom, 0.5, 1.5);
    }

    private void OnWindowPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_paper.Type != PaperTypes.Note ||
            !BodySupports(PaperBodyCapabilities.TextZoom))
        {
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
        {
            return;
        }

        var step = e.Delta > 0 ? 0.1 : -0.1;
        _controller.SetPaperTextZoom(_paper, _paper.TextZoom + step);
        e.Handled = true;
    }

    private void OpenMarkdownInDefaultEditor()
    {
        if (_paper.Type != PaperTypes.Note ||
            !IsCurrentBodyProviderMarkdown)
        {
            return;
        }

        try
        {
            var path = WriteExternalMarkdownFile();
            OpenExternalNoteFile(path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Strings.Format("OpenMarkdownFailureMessage", CurrentExternalMarkdownExtension(), ex.Message),
                Strings.Get("OpenMarkdownFailureTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private static void OpenExternalNoteFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == WindowsErrorNoAssociation)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "notepad.exe",
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add(path);
            Process.Start(startInfo);
        }
    }

    public void UpdateExternalMarkdownExtension()
    {
        if (_openMarkdownButton != null)
        {
            _openMarkdownButton.Content = ExternalOpenButtonLabel(_controller.State.ExternalMarkdownExtension);
            _openMarkdownButton.ToolTip = OpenMarkdownEditorToolTip();
            UpdateTopBarNewPaperButtons();
        }
    }


    private string OpenMarkdownEditorToolTip()
    {
        return Strings.Format("ToolTipOpenMarkdownEditor", CurrentExternalMarkdownExtension());
    }

    internal static string ExternalOpenButtonLabel(string configuredExtension)
    {
        var extension = ExternalMarkdownFileExtensions.Normalize(configuredExtension).TrimStart('.');
        if (string.IsNullOrWhiteSpace(extension))
        {
            extension = ExternalMarkdownFileExtensions.Default.TrimStart('.');
        }

        return extension.Length > 2
            ? extension[..2].ToUpperInvariant()
            : extension.ToUpperInvariant();
    }

    private string CurrentExternalMarkdownExtension()
    {
        return ExternalMarkdownFileExtensions.Normalize(_controller.State.ExternalMarkdownExtension);
    }

    private string WriteExternalMarkdownFile()
    {
        CommitPendingNoteContent();
        var directory = Path.Combine(Path.GetTempPath(), "PaperTodo");
        Directory.CreateDirectory(directory);

        var fileStem = ExternalMarkdownFileStem();
        var path = Path.Combine(directory, fileStem + CurrentExternalMarkdownExtension());
        var text = CurrentMarkdownContentForExternalRead();
        text = _controller.ImageStore.ConvertMarkdownForExternalEditor(
            _paper.Id,
            text,
            Path.Combine(directory, fileStem + "-images"),
            directory);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private string ExternalMarkdownFileStem()
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(_paper.Id ?? ""));
        return "paper-" + Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant();
    }

    private string CapsuleIconText()
    {
        if (IsScriptCapsule())
        {
            return "⚡";
        }

        return _paper.Type == PaperTypes.Note ? "✎" : "✓";
    }

    private double CapsuleIconFontSizeForCurrentPaper()
    {
        return IsScriptCapsule() ? AppTypography.Scale(15) : CapsuleIconFontSize;
    }

    private bool IsScriptCapsule()
    {
        return IsCurrentScriptCapsule();
    }

    internal bool IsCurrentScriptCapsule()
    {
        if (_paper.Type != PaperTypes.Note ||
            !IsCurrentBodyProviderMarkdown)
        {
            return false;
        }

        return _noteBox != null
            ? _liveIsScriptCapsule
            : IsScriptCapsuleContent(_paper.Content);
    }

    internal static bool IsScriptCapsuleContent(string? text)
    {
        return IsScriptCapsuleText(text ?? "");
    }

    private void ActivateFromCollapsedCapsule()
    {
        if (TryRunScriptCapsule())
        {
            return;
        }

        SetCollapsedState(false, activateOnExpand: true);
    }

    private void OpenCapsuleForEditing()
    {
        if (_paper.IsCollapsed)
        {
            if (HasDeepCapsuleSlotPlacement)
            {
                ShowMainWindowForDeepCapsuleActivation();
                SetCollapsedState(false, alignExpandedToDockedEdge: true, activateOnExpand: true);
            }
            else
            {
                SetCollapsedState(false, activateOnExpand: true);
            }

            return;
        }

        EnsureExpandedSurfaceGeometry(alignToDockedEdge: HasDeepCapsuleSlotPlacement);
        _controller.BringPaperToFront(_paper);
    }

    internal bool TryRunScriptCapsule()
    {
        if (!TryGetScriptCapsule(out var spec))
        {
            return false;
        }

        _ = ScriptExecutionService.RunAsync(spec, _controller.State, ShowScriptCapsuleFailure);
        return true;
    }

    private bool TryGetScriptCapsule(out ScriptExecutionService.ScriptSpec spec)
    {
        spec = default;
        if (_paper.Type != PaperTypes.Note || !IsCurrentBodyProviderMarkdown)
            return false;
        CommitPendingNoteContent();
        return ScriptExecutionService.TryParse(_paper.Content, allowDefaultEngine: false, out spec);
    }

    private static bool IsScriptCapsuleText(string text) =>
        ScriptExecutionService.HasMarker(text);

    private static bool IsScriptCapsuleDocument(MarkdownTextBox box) =>
        box.Document.TextLength > 0 &&
        ScriptExecutionService.IsMarker(box.GetMarkerLine(box.Document.GetLineByNumber(1), "!"));

    private void ShowScriptCapsuleFailure(string message)
    {
        if (_windowLifecycle != PaperWindowLifecycleState.Alive || IsClosed || !_paper.IsVisible)
        {
            return;
        }

        MessageBox.Show(
            message,
            Strings.Get("ScriptCapsuleFailureTitle"),
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }


}
