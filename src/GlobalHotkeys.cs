using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace PaperTodo;

internal enum GlobalShortcutGroup
{
    General,
    Labs,
    EdgeLeft,
    EdgeRight,
    PreviewLeft,
    PreviewRight
}

internal enum EdgeDigitSource
{
    Both,
    Main,
    Numpad
}

internal enum ExperimentalShortcutKind
{
    None,
    CurrentPaperPassive,
    AllSurfacesPassive,
    LockAllPapers,
    AllPapersTransparent,
    AllCapsulesTransparent,
    CurrentPaperTransparent
}

internal sealed record GlobalShortcutDefinition(
    string Id,
    string LabelKey,
    string DefaultGesture,
    GlobalShortcutGroup Group,
    StartupCommandKind StartupCommandKind = StartupCommandKind.None,
    string PreferredCapsuleSide = "",
    int EdgeOrdinal = 0,
    bool DefaultEnabled = false,
    ExperimentalShortcutKind ExperimentalKind = ExperimentalShortcutKind.None)
{
    public bool IsEdgeCapsule =>
        EdgeOrdinal is >= 1 and <= 10 &&
        PreferredCapsuleSide is DeepCapsuleSides.Left or DeepCapsuleSides.Right;

    public bool IsPreview => Group is GlobalShortcutGroup.PreviewLeft or GlobalShortcutGroup.PreviewRight;

    public bool IsExecutable =>
        StartupCommandKind != StartupCommandKind.None ||
        IsEdgeCapsule ||
        ExperimentalKind != ExperimentalShortcutKind.None;
}

internal static class GlobalShortcutCatalog
{
    public const string Show = "startup.show";
    public const string Hide = "startup.hide";
    public const string Toggle = "startup.toggle";
    public const string NewTodo = "startup.newTodo";
    public const string NewNote = "startup.newNote";
    public const string Exit = "startup.exit";
    public const string CurrentPaperPassive = "labs.passiveCurrent";
    public const string AllSurfacesPassive = "labs.passiveAll";
    public const string LockAllPapers = "labs.lockAllPapers";
    public const string AllPapersTransparent = "labs.transparentAllPapers";
    public const string AllCapsulesTransparent = "labs.transparentAllCapsules";
    public const string CurrentPaperTransparent = "labs.transparentCurrentPaper";

    public static readonly GlobalShortcutGroup[] EdgeGroups =
        [GlobalShortcutGroup.EdgeLeft, GlobalShortcutGroup.EdgeRight,
         GlobalShortcutGroup.PreviewLeft, GlobalShortcutGroup.PreviewRight];

    public static IReadOnlyList<GlobalShortcutDefinition> Definitions { get; } = BuildDefinitions();

    private static readonly Dictionary<string, GlobalShortcutDefinition> ById =
        Definitions.ToDictionary(definition => definition.Id, StringComparer.Ordinal);

    public static GlobalShortcutDefinition? Find(string id)
    {
        return ById.GetValueOrDefault(id);
    }

    public static Dictionary<string, string> NormalizeBindings(Dictionary<string, string>? source)
    {
        source ??= new Dictionary<string, string>();
        var normalized = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var definition in Definitions.Where(item => !item.IsEdgeCapsule))
        {
            if (!source.TryGetValue(definition.Id, out var configured))
            {
                configured = definition.DefaultGesture;
            }

            normalized[definition.Id] = ShortcutGesture.TryParse(configured, out var gesture)
                ? gesture.ToStorageString()
                : "";
        }

        foreach (var group in EdgeGroups)
        {
            var first = EdgeSequenceUiDefinition(group);
            var digits = DigitSource(source, group);
            var binding = DefinitionsInGroup(group)
                .Select(d => source.GetValueOrDefault(d.Id))
                .FirstOrDefault(value => ShortcutGesture.TryParse(value, out var g) &&
                    ShortcutGesture.HasEdgePrefixModifiers(g.Modifiers));
            ShortcutGesture.TryParse(binding ?? first.DefaultGesture, out var prefix);
            SetEdgeSequence(normalized, group, prefix.Modifiers, digits);
            // Old 1–9 groups have no source setting. Keep that distinction across saves
            // until the user explicitly edits the sequence or chooses a keyboard.
            if (IsLegacyLaunch(source, group)) normalized.Remove(SourceKey(group));
        }

        return normalized;
    }

    public static Dictionary<string, bool> NormalizeEnabled(Dictionary<string, bool>? source)
    {
        source ??= new Dictionary<string, bool>();
        var normalized = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var definition in Definitions.Where(item => !item.IsEdgeCapsule))
        {
            normalized[definition.Id] = source.TryGetValue(definition.Id, out var enabled)
                ? enabled
                : definition.DefaultEnabled;
        }

        foreach (var group in EdgeGroups)
        {
            var groupDefinitions = DefinitionsInGroup(group);
            var groupEnabled = false;
            var hasConfigured = false;
            foreach (var definition in groupDefinitions)
            {
                if (!source.TryGetValue(definition.Id, out var enabled))
                {
                    continue;
                }

                hasConfigured = true;
                groupEnabled |= enabled;
            }

            if (!hasConfigured)
            {
                groupEnabled = groupDefinitions[0].DefaultEnabled;
            }

            foreach (var definition in groupDefinitions)
            {
                normalized[definition.Id] = groupEnabled;
            }
        }

        return normalized;
    }

    public static IReadOnlyList<GlobalShortcutDefinition> DefinitionsInGroup(GlobalShortcutGroup group)
    {
        return Definitions.Where(item => item.Group == group).ToArray();
    }

    public static GlobalShortcutDefinition EdgeSequenceUiDefinition(GlobalShortcutGroup group)
    {
        return Definitions.First(d => d.Group == group && d.EdgeOrdinal == 1);
    }

    // Keep the source next to its sequence so that drafts, workspace copies and rollback
    // include it even for a not-yet-bound preview. Only executable IDs reach RegisterHotKey.
    private static string SourceKey(GlobalShortcutGroup group) => group switch
    {
        GlobalShortcutGroup.EdgeLeft => "edge.left.digits",
        GlobalShortcutGroup.EdgeRight => "edge.right.digits",
        GlobalShortcutGroup.PreviewLeft => "preview.left.digits",
        GlobalShortcutGroup.PreviewRight => "preview.right.digits",
        _ => throw new ArgumentOutOfRangeException(nameof(group))
    };

    private static bool IsLegacyLaunch(IReadOnlyDictionary<string, string> bindings, GlobalShortcutGroup group) =>
        group is GlobalShortcutGroup.EdgeLeft or GlobalShortcutGroup.EdgeRight &&
        !bindings.ContainsKey(SourceKey(group)) && bindings.ContainsKey(EdgeSequenceUiDefinition(group).Id);

    internal static bool IsOptionalZero(IReadOnlyDictionary<string, string> bindings, string id) =>
        Find(id) is { EdgeOrdinal: 10 } command && IsLegacyLaunch(bindings, command.Group);

    public static EdgeDigitSource DigitSource(IReadOnlyDictionary<string, string> bindings, GlobalShortcutGroup group)
    {
        if (bindings.TryGetValue(SourceKey(group), out var value) &&
            Enum.TryParse<EdgeDigitSource>(value, out var source) && Enum.IsDefined(source))
        {
            return source;
        }

        // Older builds registered only the number row. Do not claim new numpad keys on upgrade.
        return bindings.ContainsKey(EdgeSequenceUiDefinition(group).Id)
            ? EdgeDigitSource.Main : EdgeDigitSource.Both;
    }

    public static void SetEdgeSequence(Dictionary<string, string> bindings, GlobalShortcutGroup group,
        ModifierKeys modifiers, EdgeDigitSource source)
    {
        bindings[SourceKey(group)] = source.ToString();
        foreach (var member in DefinitionsInGroup(group))
        {
            bindings[member.Id] = ShortcutGesture.HasEdgePrefixModifiers(modifiers)
                ? ShortcutGesture.ForEdgeOrdinal(modifiers, member.EdgeOrdinal, source).ToStorageString()
                : "";
        }
    }

    public static IEnumerable<ShortcutGesture> RegistrationGesturesFor(
        IReadOnlyDictionary<string, string> bindings, string id, ShortcutGesture gesture, bool distinguishNumpadDigits)
    {
        var alias = Find(id) is { IsEdgeCapsule: true } definition
            ? DigitSource(bindings, definition.Group) == EdgeDigitSource.Both
            : !distinguishNumpadDigits;
        return gesture.RegistrationGestures(alias && gesture.IsDigitKey);
    }

    public static IReadOnlyCollection<string> ExecutableIds { get; } =
        Definitions.Where(definition => definition.IsExecutable)
            .Select(definition => definition.Id)
            .ToArray();

    private static IReadOnlyList<GlobalShortcutDefinition> BuildDefinitions()
    {
        var definitions = new List<GlobalShortcutDefinition>
        {
            new(Show, "ShortcutShowAll", "", GlobalShortcutGroup.General, StartupCommandKind.Show),
            new(Hide, "ShortcutHideAll", "", GlobalShortcutGroup.General, StartupCommandKind.Hide),
            new(Toggle, "ShortcutToggleVisibility", "", GlobalShortcutGroup.General, StartupCommandKind.Toggle),
            new(NewTodo, "ShortcutNewTodo", "", GlobalShortcutGroup.General, StartupCommandKind.NewTodo),
            new(NewNote, "ShortcutNewNote", "", GlobalShortcutGroup.General, StartupCommandKind.NewNote),
            new(Exit, "ShortcutExit", "", GlobalShortcutGroup.General, StartupCommandKind.Exit),
            new(
                CurrentPaperPassive,
                "LabsCurrentPaperPassive",
                "Ctrl+Alt+Shift+P",
                GlobalShortcutGroup.Labs,
                ExperimentalKind: ExperimentalShortcutKind.CurrentPaperPassive),
            new(
                AllSurfacesPassive,
                "LabsAllSurfacesPassive",
                "Ctrl+Alt+Shift+A",
                GlobalShortcutGroup.Labs,
                ExperimentalKind: ExperimentalShortcutKind.AllSurfacesPassive),
            new(
                LockAllPapers,
                "LabsLockAllPapers",
                "Ctrl+Alt+Shift+L",
                GlobalShortcutGroup.Labs,
                ExperimentalKind: ExperimentalShortcutKind.LockAllPapers),
            new(
                AllPapersTransparent,
                "LabsAllPapersTransparent",
                "Ctrl+Alt+Shift+O",
                GlobalShortcutGroup.Labs,
                ExperimentalKind: ExperimentalShortcutKind.AllPapersTransparent),
            new(
                AllCapsulesTransparent,
                "LabsAllCapsulesTransparent",
                "Ctrl+Alt+Shift+C",
                GlobalShortcutGroup.Labs,
                ExperimentalKind: ExperimentalShortcutKind.AllCapsulesTransparent),
            new(
                CurrentPaperTransparent,
                "LabsCurrentPaperTransparent",
                "Ctrl+Alt+Shift+T",
                GlobalShortcutGroup.Labs,
                ExperimentalKind: ExperimentalShortcutKind.CurrentPaperTransparent)
        };

        void AddSequence(GlobalShortcutGroup group, string prefix, string label, string side, string? modifiers = null)
        {
            for (var ordinal = 1; ordinal <= 10; ordinal++)
            {
                definitions.Add(new GlobalShortcutDefinition(
                    $"{prefix}.{ordinal}", label, modifiers == null ? "" : $"{modifiers}+{ordinal % 10}",
                    group, PreferredCapsuleSide: side, EdgeOrdinal: ordinal));
            }
        }

        AddSequence(GlobalShortcutGroup.EdgeLeft, "edge.left", "ShortcutEdgeLeftSequence", DeepCapsuleSides.Left, "Ctrl+Shift");
        AddSequence(GlobalShortcutGroup.EdgeRight, "edge.right", "ShortcutEdgeRightSequence", DeepCapsuleSides.Right, "Ctrl+Alt");
        AddSequence(GlobalShortcutGroup.PreviewLeft, "preview.left", "ShortcutPreviewLeft", DeepCapsuleSides.Left);
        AddSequence(GlobalShortcutGroup.PreviewRight, "preview.right", "ShortcutPreviewRight", DeepCapsuleSides.Right);

        return definitions;
    }
}

internal readonly record struct ShortcutGesture(Key Key, ModifierKeys Modifiers)
{
    public static ShortcutGesture ForEdgeOrdinal(ModifierKeys modifiers, int ordinal, EdgeDigitSource source = EdgeDigitSource.Main)
    {
        if (ordinal is < 1 or > 10)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinal));
        }

        return new ShortcutGesture((source == EdgeDigitSource.Numpad ? Key.NumPad0 : Key.D0) + ordinal % 10, modifiers);
    }

    public static bool HasExactlyTwoModifiers(ModifierKeys modifiers)
    {
        return CountSupportedModifiers(modifiers) == 2;
    }

    public static bool HasEdgePrefixModifiers(ModifierKeys modifiers)
    {
        var count = CountSupportedModifiers(modifiers);
        return count is >= 2 and <= 3;
    }

    public static int CountSupportedModifiers(ModifierKeys modifiers)
    {
        const ModifierKeys supported = ModifierKeys.Control |
            ModifierKeys.Alt |
            ModifierKeys.Shift |
            ModifierKeys.Windows;
        if ((modifiers & ~supported) != ModifierKeys.None)
        {
            return 0;
        }

        var count = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) count++;
        if (modifiers.HasFlag(ModifierKeys.Alt)) count++;
        if (modifiers.HasFlag(ModifierKeys.Shift)) count++;
        if (modifiers.HasFlag(ModifierKeys.Windows)) count++;
        return count;
    }

    public static bool IsEdgeOrdinalKey(Key key, int ordinal)
    {
        return ordinal is >= 1 and <= 10 &&
            (key == Key.D0 + ordinal % 10 || key == Key.NumPad0 + ordinal % 10);
    }

    public static bool IsAnyEdgeOrdinalKey(Key key)
    {
        return key is (>= Key.D0 and <= Key.D9) or (>= Key.NumPad0 and <= Key.NumPad9);
    }

    public bool IsDigitKey =>
        Key is (>= Key.D0 and <= Key.D9) or (>= Key.NumPad0 and <= Key.NumPad9);

    public ShortcutGesture NormalizeNumpadDigit()
    {
        if (Key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            var ordinal = (int)Key - (int)Key.NumPad0;
            return new ShortcutGesture((Key)((int)Key.D0 + ordinal), Modifiers);
        }
        return this;
    }

    public IEnumerable<ShortcutGesture> RegistrationGestures(bool includeDigitAlias)
    {
        yield return this;
        if (!includeDigitAlias)
        {
            yield break;
        }

        if (Key is >= Key.D0 and <= Key.D9)
        {
            var ordinal = (int)Key - (int)Key.D0;
            yield return new ShortcutGesture((Key)((int)Key.NumPad0 + ordinal), Modifiers);
        }
        else if (Key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            var ordinal = (int)Key - (int)Key.NumPad0;
            yield return new ShortcutGesture((Key)((int)Key.D0 + ordinal), Modifiers);
        }
    }

    public string ToEdgePrefixDisplayString()
    {
        if (!HasEdgePrefixModifiers(Modifiers))
        {
            return "";
        }

        return string.Join('+', ModifierParts());
    }

    public string ToEdgeSequenceDisplayString()
    {
        var prefix = ToEdgePrefixDisplayString();
        return string.IsNullOrEmpty(prefix) ? "" : $"{prefix}+1–0";
    }

    public static bool TryParse(string? text, out ShortcutGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        var modifiers = ModifierKeys.None;
        Key key = Key.None;
        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= ModifierKeys.Control;
                    continue;
                case "alt":
                    modifiers |= ModifierKeys.Alt;
                    continue;
                case "shift":
                    modifiers |= ModifierKeys.Shift;
                    continue;
                case "win":
                case "windows":
                    modifiers |= ModifierKeys.Windows;
                    continue;
            }

            if (key != Key.None || !TryParseKey(part, out key))
            {
                return false;
            }
        }

        if (modifiers == ModifierKeys.None || IsModifierKey(key) || key == Key.None)
        {
            return false;
        }

        gesture = new ShortcutGesture(key, modifiers);
        return true;
    }

    public string ToStorageString()
    {
        if (Key == Key.None)
        {
            return "";
        }

        var parts = ModifierParts();
        parts.Add(StorageKeyName(Key));
        return string.Join('+', parts);
    }

    public string ToDisplayString()
    {
        if (Key == Key.None)
        {
            return "";
        }

        return string.Join('+', DisplayParts());
    }

    public List<string> DisplayParts(string? digitRange = null)
    {
        var parts = ModifierParts();
        parts.Add(digitRange ?? DisplayKeyName(Key));
        return parts;
    }

    private List<string> ModifierParts()
    {
        var parts = new List<string>(4);
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        return parts;
    }

    private static bool TryParseKey(string text, out Key key)
    {
        if (text.Length == 1 && text[0] is >= '0' and <= '9')
        {
            key = Key.D0 + (text[0] - '0');
            return true;
        }

        if (text.Length == 1 && text[0] is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
        {
            key = Key.A + (char.ToUpperInvariant(text[0]) - 'A');
            return true;
        }

        if (!Enum.TryParse(text, ignoreCase: true, out key) ||
            !Enum.IsDefined(key) ||
            key is Key.System or Key.ImeProcessed or Key.DeadCharProcessed ||
            KeyInterop.VirtualKeyFromKey(key) == 0)
        {
            key = Key.None;
            return false;
        }
        return true;
    }

    private static string StorageKeyName(Key key)
    {
        return key is >= Key.D0 and <= Key.D9
            ? ((int)(key - Key.D0)).ToString()
            : key.ToString();
    }

    public static string DisplayKeyName(Key key)
    {
        if (key is >= Key.D0 and <= Key.D9)
        {
            return ((int)(key - Key.D0)).ToString();
        }

        if (key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            return $"Num {(int)(key - Key.NumPad0)}";
        }

        return key switch
        {
            Key.OemPlus => "+",
            Key.OemMinus => "-",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.OemSemicolon => ";",
            Key.OemQuotes => "'",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemPipe => "\\",
            Key.OemTilde => "`",
            _ => key.ToString()
        };
    }

    public static bool IsModifierKey(Key key)
    {
        return key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
    }
}

internal enum GlobalShortcutRegistrationFailure
{
    None,
    Conflict,
    SystemOccupied,
    RegistrationFailed,
    UnregistrationFailed
}

internal sealed class GlobalHotkeyManager : IDisposable
{
    private readonly Guid _ownerId = Guid.NewGuid();
    private bool _disposed;

    public GlobalHotkeyManager()
    {
        GlobalHotkeyBroker.AddOwner(_ownerId, (commandId, gesture, pressedAt) =>
        {
            if (!_disposed)
            {
                Invoked?.Invoke(commandId, gesture, pressedAt);
            }
        });
    }

    public event Action<string, ShortcutGesture, long>? Invoked;

    public IReadOnlyDictionary<string, string> ActiveBindings =>
        GlobalHotkeyBroker.ActiveBindings(_ownerId);

    public bool TryApply(
        IReadOnlyDictionary<string, string> desiredBindings,
        IReadOnlyCollection<string> activeCommandIds,
        bool distinguishNumpadDigits,
        out string? failedCommandId,
        out GlobalShortcutRegistrationFailure failure) =>
        TryApply(
            desiredBindings,
            activeCommandIds,
            activeCommandIds,
            distinguishNumpadDigits,
            out failedCommandId,
            out failure);

    public bool TryApply(
        IReadOnlyDictionary<string, string> desiredBindings,
        IReadOnlyCollection<string> activeCommandIds,
        IReadOnlyCollection<string> reservedCommandIds,
        bool distinguishNumpadDigits,
        out string? failedCommandId,
        out GlobalShortcutRegistrationFailure failure)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return GlobalHotkeyBroker.TryApply(
            _ownerId,
            desiredBindings,
            activeCommandIds,
            reservedCommandIds,
            distinguishNumpadDigits,
            out failedCommandId,
            out failure);
    }

    public void Suspend()
    {
        if (_disposed)
        {
            return;
        }
        GlobalHotkeyBroker.SuspendOwner(_ownerId);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        GlobalHotkeyBroker.RemoveOwner(_ownerId);
    }
}

internal static partial class GlobalHotkeyBroker
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private sealed class OwnerState
    {
        public required Action<string, ShortcutGesture, long> Dispatch { get; init; }
        public Dictionary<string, string> Bindings { get; set; } = new(StringComparer.Ordinal);
        public HashSet<string> ActiveCommandIds { get; set; } = new(StringComparer.Ordinal);
        public HashSet<string> ReservedCommandIds { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed record NativeBinding(
        Guid OwnerId,
        string CommandId,
        int NativeId,
        ShortcutGesture Gesture)
    {
        // Failed unregister during rollback may leave a native id in the maps.
        public bool Committed { get; set; }
    }

    private static readonly HwndSource Source;
    private static readonly Dictionary<Guid, OwnerState> Owners = new();
    private static readonly Dictionary<ShortcutGesture, NativeBinding> NativeByGesture = new();
    private static readonly Dictionary<int, NativeBinding> NativeById = new();
    private static int _nextNativeId = 1;
    private static bool _distinguishNumpadDigits;

    static GlobalHotkeyBroker()
    {
        System.Windows.Application.Current?.Dispatcher.VerifyAccess();
        var parameters = new HwndSourceParameters("PaperTodo.GlobalHotkeyBroker")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ExtendedWindowStyle = 0x00000080
        };
        Source = new HwndSource(parameters);
        Source.AddHook(WindowHook);
    }

    private static void VerifyAccess() => Source.Dispatcher.VerifyAccess();

    public static void AddOwner(Guid ownerId, Action<string, ShortcutGesture, long> dispatch)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(dispatch);
        if (!Owners.TryAdd(ownerId, new OwnerState { Dispatch = dispatch }))
        {
            throw new InvalidOperationException("A global hotkey owner with the same id already exists.");
        }
    }

    public static IReadOnlyDictionary<string, string> ActiveBindings(Guid ownerId)
    {
        VerifyAccess();
        if (!Owners.TryGetValue(ownerId, out var owner))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var active = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in NativeByGesture.Values)
        {
            if (item.OwnerId == ownerId && item.Committed &&
                owner.Bindings.TryGetValue(item.CommandId, out var binding))
                active[item.CommandId] = binding;
        }
        return active;
    }

    public static bool TryApply(
        Guid ownerId,
        IReadOnlyDictionary<string, string> desiredBindings,
        IReadOnlyCollection<string> activeCommandIds,
        IReadOnlyCollection<string> reservedCommandIds,
        bool distinguishNumpadDigits,
        out string? failedCommandId,
        out GlobalShortcutRegistrationFailure failure)
    {
        VerifyAccess();
        failedCommandId = null;
        failure = GlobalShortcutRegistrationFailure.None;
        if (!Owners.ContainsKey(ownerId))
        {
            failure = GlobalShortcutRegistrationFailure.RegistrationFailed;
            return false;
        }

        var candidateBindings = new Dictionary<string, string>(desiredBindings, StringComparer.Ordinal);
        var candidateActive = activeCommandIds.ToHashSet(StringComparer.Ordinal);
        var candidateReserved = reservedCommandIds.ToHashSet(StringComparer.Ordinal);
        candidateReserved.UnionWith(candidateActive);

        if (!TryBuildCombinedPlan(
                ownerId,
                candidateBindings,
                candidateActive,
                candidateReserved,
                distinguishNumpadDigits,
                out var desiredNative,
                out failedCommandId))
        {
            failure = GlobalShortcutRegistrationFailure.Conflict;
            return false;
        }

        var newlyRegistered = new List<ShortcutGesture>();
        foreach (var pair in desiredNative)
        {
            if (NativeByGesture.TryGetValue(pair.Key, out var existing))
            {
                if (Owners.ContainsKey(existing.OwnerId))
                {
                    continue;
                }

                // A disposed manager may leave an inert native registration behind if Windows
                // refused its final UnregisterHotKey. Retry that cleanup only when the gesture is
                // needed again; never transfer an unverified stale registration to a new owner.
                if (!TryUnregisterGesture(pair.Key))
                {
                    failure = GlobalShortcutRegistrationFailure.UnregistrationFailed;
                    failedCommandId = pair.Value.CommandId;
                    RollbackNewRegistrations(newlyRegistered);
                    return false;
                }
            }

            if (!TryRegisterGesture(pair.Key, out var nativeId, out failure))
            {
                if (failure == GlobalShortcutRegistrationFailure.SystemOccupied &&
                    GlobalShortcutCatalog.IsOptionalZero(
                        pair.Value.OwnerId == ownerId ? candidateBindings : Owners[pair.Value.OwnerId].Bindings,
                        pair.Value.CommandId))
                {
                    failure = GlobalShortcutRegistrationFailure.None;
                    continue;
                }
                failedCommandId = pair.Value.CommandId;
                RollbackNewRegistrations(newlyRegistered);
                return false;
            }

            var native = new NativeBinding(
                pair.Value.OwnerId,
                pair.Value.CommandId,
                nativeId,
                pair.Key);
            NativeByGesture[pair.Key] = native;
            NativeById[nativeId] = native;
            newlyRegistered.Add(pair.Key);
        }

        var removedRegistrations = new List<(ShortcutGesture Gesture, NativeBinding Binding)>();
        foreach (var pair in NativeByGesture.ToArray())
        {
            if (desiredNative.ContainsKey(pair.Key))
            {
                continue;
            }

            if (!TryUnregisterGesture(pair.Key))
            {
                if (!Owners.ContainsKey(pair.Value.OwnerId))
                {
                    // The logical owner is already gone. Keep this failed native release inert and
                    // let a future request for the same gesture retry cleanup without blocking
                    // unrelated hotkey changes.
                    continue;
                }

                failure = GlobalShortcutRegistrationFailure.UnregistrationFailed;
                failedCommandId = pair.Value.OwnerId == ownerId
                    ? pair.Value.CommandId
                    : candidateActive.FirstOrDefault() ?? candidateReserved.FirstOrDefault();
                RollbackNewRegistrations(newlyRegistered);
                RestoreRemovedRegistrations(removedRegistrations);
                return false;
            }

            removedRegistrations.Add((pair.Key, pair.Value));
        }

        var keypad = desiredNative.FirstOrDefault(p => NeedsKeypadNavigation(p.Key, p.Value.CommandId));
        if (keypad.Value.CommandId != null && !EnsureKeypadListener())
        {
            failedCommandId = keypad.Value.CommandId;
            failure = GlobalShortcutRegistrationFailure.RegistrationFailed;
            RollbackNewRegistrations(newlyRegistered);
            RestoreRemovedRegistrations(removedRegistrations);
            return false;
        }

        foreach (var pair in desiredNative)
        {
            if (!NativeByGesture.TryGetValue(pair.Key, out var current))
            {
                continue;
            }
            current.Committed = true;
            if (current.OwnerId == pair.Value.OwnerId &&
                string.Equals(current.CommandId, pair.Value.CommandId, StringComparison.Ordinal))
            {
                continue;
            }

            var updated = current with { OwnerId = pair.Value.OwnerId, CommandId = pair.Value.CommandId };
            NativeByGesture[pair.Key] = updated;
            NativeById[current.NativeId] = updated;
        }

        var owner = Owners[ownerId];
        owner.Bindings = candidateBindings;
        owner.ActiveCommandIds = candidateActive;
        owner.ReservedCommandIds = candidateReserved;
        _distinguishNumpadDigits = distinguishNumpadDigits;
        RefreshKeypadRoutes();
        return true;
    }

    public static void SuspendOwner(Guid ownerId)
    {
        VerifyAccess();
        if (!Owners.TryGetValue(ownerId, out var owner))
        {
            return;
        }

        _ = TryApply(
            ownerId,
            owner.Bindings,
            Array.Empty<string>(),
            owner.ReservedCommandIds,
            _distinguishNumpadDigits,
            out _,
            out _);
    }

    public static void RemoveOwner(Guid ownerId)
    {
        VerifyAccess();
        if (!Owners.Remove(ownerId))
        {
            return;
        }

        // Disposal is monotonic: never roll back a native release that already succeeded just
        // because Windows refused a later UnregisterHotKey. Failed releases remain in the native
        // maps as inert residue; WindowHook cannot dispatch them after the logical owner is gone,
        // and a future request for the same gesture retries cleanup before registration.
        foreach (var pair in NativeByGesture
                     .Where(pair => pair.Value.OwnerId == ownerId)
                     .ToArray())
        {
            _ = TryUnregisterGesture(pair.Key);
        }
        RefreshKeypadRoutes();
    }

    private static void RollbackNewRegistrations(IEnumerable<ShortcutGesture> gestures)
    {
        foreach (var gesture in gestures.Reverse())
        {
            // A failed release can leave a native registration in the maps, but dispatch validates
            // every WM_HOTKEY against the owner's last committed plan. Rollback residue is therefore
            // inert immediately and a later apply retries the native cleanup.
            _ = TryUnregisterGesture(gesture);
        }
    }

    private static void RestoreRemovedRegistrations(
        IEnumerable<(ShortcutGesture Gesture, NativeBinding Binding)> registrations)
    {
        foreach (var (gesture, binding) in registrations.Reverse())
        {
            _ = TryRestoreGesture(gesture, binding);
        }
    }

    private static bool TryRestoreGesture(ShortcutGesture gesture, NativeBinding binding)
    {
        if (!RegisterHotKey(
                Source.Handle,
                binding.NativeId,
                NativeModifiers(gesture.Modifiers) | ModNoRepeat,
                (uint)KeyInterop.VirtualKeyFromKey(gesture.Key)))
        {
            return false;
        }

        var restored = binding with { Gesture = gesture };
        NativeByGesture[gesture] = restored;
        NativeById[restored.NativeId] = restored;
        return true;
    }

    private static bool TryBuildCombinedPlan(
        Guid candidateOwnerId,
        IReadOnlyDictionary<string, string> candidateBindings,
        IReadOnlySet<string> candidateActive,
        IReadOnlySet<string> candidateReserved,
        bool distinguishNumpadDigits,
        out Dictionary<ShortcutGesture, (Guid OwnerId, string CommandId)> desiredNative,
        out string? failedCommandId)
    {
        desiredNative = new Dictionary<ShortcutGesture, (Guid OwnerId, string CommandId)>();
        failedCommandId = null;
        var reservations = new Dictionary<ShortcutGesture, (Guid OwnerId, string CommandId)>();

        foreach (var ownerPair in Owners)
        {
            var ownerId = ownerPair.Key;
            var owner = ownerPair.Value;
            var bindings = ownerId == candidateOwnerId ? candidateBindings : owner.Bindings;
            var reserved = ownerId == candidateOwnerId ? candidateReserved : owner.ReservedCommandIds;
            var active = ownerId == candidateOwnerId ? candidateActive : owner.ActiveCommandIds;

            foreach (var commandId in reserved)
            {
                if (!bindings.TryGetValue(commandId, out var text) ||
                    string.IsNullOrWhiteSpace(text) ||
                    !ShortcutGesture.TryParse(text, out var gesture) ||
                    gesture.Key == Key.None)
                {
                    continue;
                }

                var optional = GlobalShortcutCatalog.IsOptionalZero(bindings, commandId);
                var enabled = active.Contains(commandId);
                foreach (var registrationGesture in GlobalShortcutCatalog.RegistrationGesturesFor(
                             bindings, commandId,
                             gesture,
                             distinguishNumpadDigits))
                {
                    // An upgraded tenth slot may use a free zero, but must yield to
                    // explicit bindings, including plugins registered later or suspended.
                    if (optional)
                    {
                        if (enabled && !reservations.ContainsKey(registrationGesture))
                            desiredNative[registrationGesture] = (ownerId, commandId);
                        continue;
                    }
                    if (reservations.TryGetValue(registrationGesture, out var existing))
                    {
                        if (ownerId == candidateOwnerId)
                        {
                            failedCommandId = commandId;
                        }
                        else if (existing.OwnerId == candidateOwnerId)
                        {
                            failedCommandId = existing.CommandId;
                        }
                        return false;
                    }
                    reservations[registrationGesture] = (ownerId, commandId);
                    if (enabled)
                        desiredNative[registrationGesture] = (ownerId, commandId);
                    else
                        desiredNative.Remove(registrationGesture);
                }
            }
        }

        return true;
    }

    private static bool TryRegisterGesture(
        ShortcutGesture gesture,
        out int nativeId,
        out GlobalShortcutRegistrationFailure failure)
    {
        nativeId = _nextNativeId++;
        failure = GlobalShortcutRegistrationFailure.None;
        if (RegisterHotKey(
                Source.Handle,
                nativeId,
                NativeModifiers(gesture.Modifiers) | ModNoRepeat,
                (uint)KeyInterop.VirtualKeyFromKey(gesture.Key)))
        {
            return true;
        }

        failure = Marshal.GetLastWin32Error() == ErrorHotkeyAlreadyRegistered
            ? GlobalShortcutRegistrationFailure.SystemOccupied
            : GlobalShortcutRegistrationFailure.RegistrationFailed;
        return false;
    }

    private static bool TryUnregisterGesture(ShortcutGesture gesture)
    {
        if (!NativeByGesture.TryGetValue(gesture, out var native))
        {
            return true;
        }

        if (!UnregisterHotKey(Source.Handle, native.NativeId))
        {
            return false;
        }

        NativeByGesture.Remove(gesture);
        NativeById.Remove(native.NativeId);
        return true;
    }

    private static IntPtr WindowHook(
        IntPtr hwnd,
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (msg == WmHotkey && NativeById.TryGetValue(wParam.ToInt32(), out var native))
        {
            if (native.Committed && Owners.TryGetValue(native.OwnerId, out var owner))
            {
                // Include time spent waiting in the UI message queue. Both Win32 clocks
                // wrap at 32 bits, so subtract them before moving to the managed clock.
                var queued = unchecked(GetTickCount() - GetMessageTime());
                owner.Dispatch(native.CommandId, native.Gesture, Environment.TickCount64 - queued);
            }
            handled = true;
        }

        return IntPtr.Zero;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetTickCount();
    [DllImport("user32.dll")]
    private static extern uint GetMessageTime();

    private static uint NativeModifiers(ModifierKeys modifiers)
    {
        var result = 0u;
        if (modifiers.HasFlag(ModifierKeys.Alt)) result |= ModAlt;
        if (modifiers.HasFlag(ModifierKeys.Control)) result |= ModControl;
        if (modifiers.HasFlag(ModifierKeys.Shift)) result |= ModShift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) result |= ModWin;
        return result;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
