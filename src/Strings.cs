using System.Globalization;
using System.Resources;
using System.Collections.Generic;

namespace PaperTodo;

public static class Strings
{
    private static readonly ResourceManager Manager = new("PaperTodo.Resources.Strings", typeof(Strings).Assembly);

    private static readonly IReadOnlyDictionary<string, string[]> Supplemental =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SettingsUiLanguage"] = ["界面语言", "Interface language", "表示言語", "인터페이스 언어"],
            ["TipSettingsUiLanguage"] = ["选择界面语言；重启 PaperTodo 后生效。", "Choose the interface language; restart PaperTodo to apply.", "表示言語を選択します。PaperTodo の再起動後に反映されます。", "인터페이스 언어를 선택합니다. PaperTodo를 다시 시작하면 적용됩니다."],
            ["UiLanguageSystem"] = ["跟随系统", "Follow system", "システムに従う", "시스템 설정 따름"],
            ["UiLanguageZhHans"] = ["简体中文", "简体中文", "简体中文", "简体中文"],
            ["UiLanguageEnglish"] = ["English", "English", "English", "English"],
            ["UiLanguageJapanese"] = ["日本語", "日本語", "日本語", "日本語"],
            ["UiLanguageKorean"] = ["한국어", "한국어", "한국어", "한국어"],
            ["SettingsDistinguishNumpadShortcutDigits"] = ["区分小键盘数字键", "Distinguish numpad digits", "テンキー数字を区別", "숫자 키패드 숫자 구분"],
            ["TipSettingsDistinguishNumpadShortcutDigits"] = ["开启后数字键与小键盘数字键可分别注册；关闭后两者混合响应，但不会修改已保存的快捷键。快速启动侧边胶囊不受影响。", "When enabled, number-row and numpad digits can be registered separately. When disabled, either key triggers the stored binding without rewriting it. Edge quick-launch sequences are unchanged.", "オンでは数字列とテンキーを別々に登録できます。オフでは保存値を書き換えず両方で反応します。端のクイック起動シーケンスには影響しません。", "켜면 숫자열과 숫자 키패드를 따로 등록할 수 있습니다. 끄면 저장된 값을 바꾸지 않고 둘 다 반응합니다. 가장자리 빠른 실행 시퀀스에는 영향을 주지 않습니다."],
            ["ShortcutNumpadModeConflictTitle"] = ["小键盘快捷键冲突", "Numpad shortcut conflict", "テンキーショートカットの競合", "숫자 키패드 단축키 충돌"],
            ["ShortcutNumpadModeConflictMessage"] = ["无法切换小键盘模式：现有快捷键存在数字键/小键盘冲突，或混合响应所需的组合已被其他程序占用。现有快捷键不会被修改。", "The numpad mode could not be changed because existing bindings conflict across number-row/numpad digits, or a required mixed-mode combination is already owned by another app. Existing bindings were not changed.", "既存の数字列/テンキー割り当てが競合しているか、混合応答に必要な組み合わせを他のアプリが使用しているため切り替えできません。既存の割り当ては変更されません。", "기존 숫자열/숫자 키패드 바인딩이 충돌하거나 혼합 응답에 필요한 조합을 다른 앱이 사용 중이라 모드를 변경할 수 없습니다. 기존 바인딩은 변경되지 않습니다."],
            ["LabsAdvancedShortcuts"] = ["高级快捷键", "Advanced shortcuts", "高度なショートカット", "고급 바로 가기"],
            ["LabsFocusInactiveGroup"] = ["失焦", "Inactive", "非アクティブ", "비활성"],
            ["LabsFocusRestingGroup"] = ["静置", "Resting", "静置", "유휴"],
            ["LabsDockedCapsuleBehavior"] = ["贴边胶囊", "Docked capsules", "端のカプセル", "가장자리 캡슐"],
            ["LabsFocusRestingOpacity"] = ["胶囊自动半透明", "Fade capsules automatically", "カプセルを自動で半透明に", "캡슐 자동 반투명"],
            ["TipLabsFocusRestingOpacity"] = ["仅影响普通胶囊和贴边胶囊的静置状态；悬停、激活或拖动时恢复为不透明。默认不影响主胶囊，可在下方选择同时应用。", "Affects ordinary and docked capsules while resting; hover, activation, or dragging restores full opacity. The master capsule is excluded by default and can be included below.", "通常カプセルと端のカプセルの静置時だけ半透明にし、ホバー・アクティブ化・ドラッグで不透明に戻します。マスターカプセルは既定では対象外で、下の項目から含められます。", "일반 캡슐과 가장자리 캡슐의 유휴 상태에만 적용되며, 호버·활성화·드래그 시 불투명하게 돌아옵니다. 마스터 캡슐은 기본적으로 제외되며 아래에서 포함할 수 있습니다."],
            ["LabsFocusRestingIncludeMaster"] = ["主胶囊也透明", "Include master capsule", "マスターカプセルにも適用", "마스터 캡슐도 투명"],
            ["LabsFocusRestingAlways"] = ["激活时也保持透明", "Keep transparent while active", "操作中も透明を維持", "활성 상태에서도 투명 유지"],
            ["TipLabsWindowTetheringFixed"] = ["把顶栏关联图标拖到其他软件窗口即可绑定；折叠与展开保留绑定。程序退出后绑定仍保留，可右键关联图标重新打开。目标窗口最小化或隐藏时纸片暂时隐藏；此时手动显示纸片会解除绑定。", "Drag the title-bar link icon onto another app window to bind it; collapsing and expanding preserve the binding. The binding remains after the app exits, and its menu can reopen the app. Minimizing or hiding a running target temporarily hides the paper; manually showing the paper at that point detaches it.", "上部の連携アイコンを別アプリのウィンドウへドラッグすると連携します。折りたたみ・展開やアプリ終了後も連携を保持し、アイコンの右クリックからアプリを再起動できます。起動中の対象が最小化・非表示になると紙も一時的に隠れ、この状態で紙を手動表示すると連携を解除します。", "상단 연결 아이콘을 다른 앱 창으로 드래그하면 연결됩니다. 접기와 펼치기 또는 앱 종료 후에도 연결을 유지하며, 아이콘을 오른쪽 클릭해 앱을 다시 열 수 있습니다. 실행 중인 대상 창을 최소화하거나 숨기면 메모도 임시로 숨겨지고, 이때 메모를 수동으로 표시하면 연결이 해제됩니다."],
            ["LabsInteractionLock"] = ["交互锁定", "Interaction lock", "操作ロック", "상호 작용 잠금"],
            ["LabsLockAllPapers"] = ["锁定全部便签", "Lock all papers", "すべての紙をロック", "모든 메모 잠금"],
            ["TipLabsLockAllPapers"] = ["切换全部普通与插件便签的交互锁定。", "Toggle interaction lock for all regular and plugin papers.", "通常およびプラグインの紙をすべてロックします。", "일반 및 플러그인 메모를 모두 잠급니다."],
            ["LabsAllowLockIconUnlock"] = ["允许点击锁头解锁", "Allow lock icon to unlock", "ロックアイコンで解除を許可", "잠금 아이콘으로 해제 허용"],
            ["TipLabsAllowLockIconUnlock"] = ["关闭后锁头仅作提示，只能通过快捷键解锁。", "When off, the lock is only an indicator and the shortcut is required to unlock.", "オフの場合、ロックは表示のみで解除にはショートカットが必要です。", "끄면 잠금은 표시만 하며 단축키로만 해제할 수 있습니다."],
            ["LabsUnlockAllPapers"] = ["解锁全部便签", "Unlock all papers", "すべての紙のロックを解除", "모든 메모 잠금 해제"],
            ["LabsShortcutTransparency"] = ["快捷透明度", "Shortcut transparency", "ショートカット透明度", "단축키 투명도"],
            ["LabsShortcutOpacityLevel"] = ["透明度值", "Opacity level", "透明度", "투명도 값"],
            ["LabsAllPapersTransparent"] = ["切换全部纸片透明", "Toggle all papers transparent", "すべての紙の透明を切替", "모든 메모 투명 전환"],
            ["TipLabsAllPapersTransparent"] = ["部分透明时会先统一设为透明；全部已透明时再次按下才取消。", "If only some are transparent, all become transparent; press again only when all are transparent to cancel.", "一部だけ透明な場合はすべて透明にし、全て透明な場合のみ再度押すと解除します。", "일부만 투명하면 모두 투명하게 만들고, 모두 투명할 때 다시 눌러 해제합니다."],
            ["LabsAllCapsulesTransparent"] = ["切换全部胶囊透明", "Toggle all capsules transparent", "すべてのカプセルの透明を切替", "모든 캡슐 투명 전환"],
            ["TipLabsAllCapsulesTransparent"] = ["显式透明优先于空闲半透明，并统一作用于全部胶囊。", "Explicit transparency overrides idle transparency and applies to all capsules.", "明示的な透明度はアイドル透明度より優先され、全カプセルに適用されます。", "명시적 투명도는 유휴 투명도보다 우선하며 모든 캡슐에 적용됩니다."],
            ["LabsCurrentPaperTransparent"] = ["切换当前焦点纸片透明", "Toggle focused paper transparent", "フォーカス中の紙の透明を切替", "현재 포커스 메모 투명 전환"],
            ["TipLabsCurrentPaperTransparent"] = ["只作用于快捷键触发时拥有焦点的普通或插件纸片。", "Affects only the regular or plugin paper focused when the shortcut fires.", "ショートカット実行時にフォーカス中の通常またはプラグインの紙だけに作用します。", "단축키 실행 시 포커스된 일반 또는 플러그인 메모에만 적용됩니다."],
            ["LabsHideInactiveTopBarButtons"] = ["失焦隐藏顶栏按钮", "Hide inactive top-bar buttons", "非アクティブ時に上部ボタンを隠す", "비활성 상단 버튼 숨기기"],
            ["TipLabsHideInactiveTopBarButtons"] = ["纸片失去焦点时隐藏顶栏操作按钮；悬停或重新激活时显示，并保留原布局空间。", "Hide top-bar action buttons while the paper is inactive; reveal them on hover or activation without changing layout.", "紙が非アクティブな間は上部の操作ボタンを隠し、ホバーまたは再アクティブ化で表示します。レイアウト幅は保持します。", "메모가 비활성일 때 상단 작업 버튼을 숨기고, 마우스를 올리거나 다시 활성화하면 표시합니다. 레이아웃 공간은 유지합니다."],
            ["LabsHideInactiveTitleBar"] = ["失焦隐藏标题栏", "Hide inactive title bar", "非アクティブ時にタイトルバーを隠す", "비활성 제목 표시줄 숨기기"],
            ["TipLabsHideInactiveTitleBar"] = ["浮动纸片失焦时淡出标题栏区域，完全隐藏后可点击到后面的窗口；窗口尺寸、正文与底边位置不动，重新激活时恢复。最大化和 Snap 状态保持完整标题栏。", "Fade out the title-bar area when a floating paper becomes inactive. Once fully hidden, clicks pass through to windows behind it. Window size, body and bottom edge stay fixed; activation restores the title bar. Maximized and snapped papers keep the full title bar.", "フローティング紙が非アクティブになるとタイトルバー領域をフェードアウトし、完全に隠れた領域は背後のウィンドウをクリックできます。ウィンドウサイズ、本文と下端の位置は変わらず、再アクティブ化で復元します。最大化・スナップ時はタイトルバーを表示します。", "플로팅 메모가 비활성화되면 제목 표시줄 영역이 서서히 사라지며, 완전히 숨겨진 영역에서는 뒤쪽 창을 클릭할 수 있습니다. 창 크기와 본문 및 아래쪽 위치는 유지되며 다시 활성화하면 복원됩니다. 최대화 및 스냅 상태에서는 전체 제목 표시줄을 유지합니다."],
            ["LabsDockedCapsulesNonTopmost"] = ["允许贴边胶囊非置顶", "Allow docked capsules below topmost", "端に固定したカプセルの非最前面を許可", "가장자리 캡슐 비고정 허용"],
            ["TipLabsDockedCapsulesNonTopmost"] = ["开启后贴边胶囊和主胶囊不再保持置顶；展开纸片仍按自身置顶设置。", "When enabled, docked and master capsules no longer stay topmost; expanded papers keep their own topmost setting.", "有効にすると端のカプセルとマスターカプセルは最前面を維持せず、展開した紙は個別設定に従います。", "켜면 가장자리 및 마스터 캡슐이 항상 위를 유지하지 않으며 펼친 메모는 자체 설정을 따릅니다."],
            ["LabsFocusOpacity"] = ["失焦与静止透明", "Inactive and resting transparency", "非アクティブ・静止時の透明度", "비활성·정지 투명도"],
            ["LabsRestingCapsuleOpacityIncludeMaster"] = ["覆盖主胶囊", "Include master capsule", "マスターカプセルにも適用", "마스터 캡슐에도 적용"],
            ["LabsRestingCapsuleOpacityAlways"] = ["无论是否激活都透明", "Keep transparent while active", "操作中も透明を維持", "활성 상태에서도 투명 유지"],
            ["LabsMcpCopyAiSkill"] = ["复制 AI Skill", "Copy AI skill", "AI Skill をコピー", "AI Skill 복사"],
            ["SettingsShowTodoBottomBar"] = ["显示待办底栏", "Show todo bottom bar", "ToDo の下部バーを表示", "할 일 하단 바 표시"],
            ["TipShowTodoBottomBar"] = ["显示底部快速新建区域；拖动待办时这里会变成删除区。关闭后同时隐藏底栏并禁用拖入删除。", "Show the quick-add bar at the bottom of todo papers. While dragging todos it becomes the delete target; turning this off hides the bar and disables drag-to-delete.", "ToDo の下部にクイック追加バーを表示します。ドラッグ中は削除領域に変わります。オフにするとバーを隠し、ドラッグによる削除も無効になります。", "할 일 하단에 빠른 추가 바를 표시합니다. 드래그 중에는 삭제 영역으로 바뀝니다. 끄면 하단 바가 숨겨지고 드래그 삭제도 비활성화됩니다."],
            ["SettingsAutoMoveCompletedTodosToBottom"] = ["已完成待办自动置底", "Move completed todos to bottom", "完了したToDoを下へ移動", "완료된 할 일을 아래로 이동"],
            ["TipAutoMoveCompletedTodosToBottom"] = ["完成待办时移到已完成区域末尾；取消完成时移到未完成区域末尾。开启“自动清除已完成待办”时暂时禁用，但会保留此设置。", "Move a completed todo to the end of the completed group; restoring it moves it to the end of the active group. This is temporarily disabled while auto-clear is on, without forgetting the setting.", "完了時は完了グループの末尾へ、未完了に戻すと未完了グループの末尾へ移動します。完了項目の自動削除中は無効になりますが、設定値は保持されます。", "완료하면 완료 그룹의 끝으로, 완료를 취소하면 미완료 그룹의 끝으로 이동합니다. 완료 항목 자동 삭제가 켜져 있으면 잠시 비활성화되지만 설정은 유지됩니다."],
            ["LabsTodoReminderSoundEnabled"] = ["允许提醒声音", "Play reminder sound", "リマインダー音を鳴らす", "미리 알림 소리 허용"],
            ["TipLabsTodoReminderSoundEnabled"] = ["开启后提醒触发时播放声音。程序目录中的有效 papertodo.wav 会优先于所选 Windows 系统声音。", "Play a sound when a reminder fires. A valid papertodo.wav beside the app takes priority over the selected Windows system sound.", "有効にするとリマインダー時に音を鳴らします。アプリと同じフォルダーの有効な papertodo.wav が、選択した Windows システム音より優先されます。", "켜면 미리 알림이 울릴 때 소리를 재생합니다. 프로그램 폴더의 유효한 papertodo.wav가 선택한 Windows 시스템 소리보다 우선합니다."],
            ["LabsTodoReminderSound"] = ["提醒声音", "Reminder sound", "リマインダー音", "미리 알림 소리"],
            ["TipLabsTodoReminderSound"] = ["选择 Windows 系统声音。若程序目录存在可读取的 papertodo.wav，则自动优先使用；文件无效或播放失败时回退到这里的选择。", "Choose a Windows system sound. A readable papertodo.wav beside the app is used first; invalid or failed custom audio falls back to this choice.", "Windows のシステム音を選びます。アプリと同じフォルダーに読み取り可能な papertodo.wav があれば優先し、無効または再生失敗時はこの音へ戻ります。", "Windows 시스템 소리를 선택합니다. 프로그램 폴더에 읽을 수 있는 papertodo.wav가 있으면 우선 사용하며, 유효하지 않거나 재생에 실패하면 이 선택으로 돌아갑니다."],
            ["TodoReminderSoundAsterisk"] = ["提示音", "Asterisk", "通知", "알림"],
            ["TodoReminderSoundBeep"] = ["蜂鸣", "Beep", "ビープ", "비프"],
            ["TodoReminderSoundExclamation"] = ["感叹", "Exclamation", "警告", "경고"],
            ["TodoReminderSoundHand"] = ["严重警告", "Critical stop", "重大な警告", "심각한 경고"],
            ["TodoReminderSoundQuestion"] = ["询问", "Question", "質問", "질문"],
            ["TodoCollapseFold"] = ["收起待办", "Collapse todo", "ToDo を折りたたむ", "할 일 접기"],
            ["TodoExpandFold"] = ["展开待办", "Expand todo", "ToDo を展開", "할 일 펼치기"],
            ["TodoPasteTruncatedTitle"] = ["粘贴内容已截断", "Paste was truncated", "貼り付け内容を切り詰めました", "붙여넣기 내용이 잘렸습니다"],
            ["TodoPasteItemLimitMessage"] = ["本次最多插入前 {0} 条待办，其余未插入。", "Only the first {0} todos were inserted; the rest were not inserted.", "先頭の {0} 件だけを挿入し、残りは挿入しませんでした。", "앞의 {0}개 할 일만 삽입했고 나머지는 삽입하지 않았습니다."],
            ["TodoPasteTextLimitMessage"] = ["待办最多支持 {0} 个字符，超出部分未插入。", "A todo can contain at most {0} characters; excess text was not inserted.", "ToDo は最大 {0} 文字です。超えた部分は挿入しませんでした。", "할 일은 최대 {0}자까지 지원하며 초과한 텍스트는 삽입하지 않았습니다."],
            ["NoteInputLimitTitle"] = ["笔记已达上限", "Note limit reached", "ノートの上限に達しました", "메모 한도에 도달했습니다"],
            ["NoteInputLimitMessage"] = ["笔记最多支持 {0} 个字符。请删除部分内容后再继续输入。", "A note can contain at most {0} characters. Delete some content before typing more.", "ノートは最大 {0} 文字です。続けて入力するには一部の内容を削除してください。", "메모는 최대 {0}자까지 입력할 수 있습니다. 계속 입력하려면 일부 내용을 삭제해 주세요."],
            ["SettingsPaperBackgroundTransparencyTitle"] = ["背景透明", "Background transparency", "背景の透過", "배경 투명도"],
            ["SettingsPaperBackgroundTransparent"] = ["开启待办纸/笔记纸背景透明", "Transparent todo/note paper background", "ToDo・ノート紙の背景を透過する", "할 일/노트 메모 배경 투명 사용"],
            ["TipPaperBackgroundTransparent"] = ["开启后仅将展开的待办纸与笔记纸背景变为透明，文字、勾选框与图标保持清晰；折叠为胶囊时保留原有外观。单张纸片可在右键菜单或纸片管理页独立覆写。", "Makes only the background of expanded todo and note papers transparent while keeping text, checkboxes, and icons crisp. Collapsed capsules keep their normal surface. Individual papers can override this from their menu or Paper Management.", "展開した ToDo やノート紙の背景だけを透過し、文字・チェックボックス・アイコンは鮮明に保ちます。カプセル化時は通常表示を維持し、個別の紙ごとにメニューや紙管理ページで上書きできます。", "펼쳐진 할 일 및 노트 메모의 배경만 투명하게 만들고 텍스트, 체크박스, 아이콘은 선명하게 유지합니다. 캡슐 상태에서는 기존 외형을 유지하며 개별 메모 메뉴나 메모 관리 페이지에서 따로 덮어쓸 수 있습니다."],
            ["SettingsPaperBackgroundOpacity"] = ["背景不透明度", "Background opacity", "背景の不透明度", "배경 불투명도"],
            ["TipPaperBackgroundOpacity"] = ["0% 时背景完全透明（空白区域仍可点击和拖拽，不会穿透），100% 时恢复实色背景；拖动滑块可实时预览。", "0% makes the background fully transparent while keeping blank areas clickable and draggable; 100% restores a solid background. Drag the slider for live preview.", "0% で背景が完全に透明になり（余白のクリックやドラッグは維持）、100% で不透明に戻ります。スライダーでリアルタイムにプレビューできます。", "0%에서는 배경이 완전히 투명해지며(빈 영역 클릭과 드래그 유지) 100%에서는 불투명한 배경으로 돌아갑니다. 슬라이더를 드래그해 실시간으로 미리 볼 수 있습니다."],
            ["MenuBackgroundTransparency"] = ["背景透明", "Background transparency", "背景の透過", "배경 투명"],
            ["MenuBackgroundTransparencyFollowGlobal"] = ["跟随全局设置", "Follow global setting", "全体設定に従う", "전역 설정 따르기"],
            ["MenuBackgroundTransparencyOn"] = ["开启背景透明", "Transparent background", "背景透過をオン", "배경 투명 켜기"],
            ["MenuBackgroundTransparencyOff"] = ["关闭背景透明（实色）", "Solid background", "背景透過をオフ（不透明）", "배경 투명 끄기(불투명)"],
            ["MenuBackgroundOpacityFullTransparent"] = ["0%（全透明）", "0% (Full transparent)", "0%（完全透明）", "0%(완전 투명)"],
            ["MenuOpenPaperManagement"] = ["纸片管理…", "Manage papers…", "紙の管理…", "메모 관리…"],
            ["SettingsPaperManagement"] = ["纸片管理", "Papers", "紙の管理", "메모 관리"],
            ["SettingsPaperManagementIntro"] = ["在此统一修改纸片名称、拖拽或使用按钮调整纸片前后顺序（顺序同步应用于托盘列表与贴边胶囊），也可为单张纸片单独设置背景透明与不透明度。", "Rename papers, drag or use buttons to reorder them (synced to the tray list and edge capsules), and override background transparency for individual papers.", "ここで紙の名前変更やドラッグ・ボタンによる並び替え（トレイ一覧と端のカプセルに同期）、個別の背景透過設定を行えます。", "여기서 메모 이름을 변경하고 드래그나 버튼으로 순서를 조정(트레이 목록과 가장자리 캡슐에 동기화)하며 개별 메모의 배경 투명도를 설정할 수 있습니다."],
            ["PaperManagementEmpty"] = ["当前工作区暂无纸片，可点击右上角新建待办或笔记。", "There are no papers in this workspace yet. Use the buttons above to create a todo or note.", "このワークスペースにはまだ紙がありません。右上のボタンから ToDo やノートを作成できます。", "현재 작업 공간에 메모가 없습니다. 오른쪽 위 버튼으로 할 일 또는 노트를 새로 만드세요."],
            ["PaperManagementRenameTip"] = ["双击或点击右侧铅笔按钮修改纸片名称（留空可恢复默认标题）", "Double-click or press the pencil button to rename (leave blank to restore default title)", "ダブルクリックまたは右の鉛筆ボタンで名前を変更（空欄で既定タイトルに戻ります）", "두 번 클릭하거나 오른쪽 연필 버튼을 눌러 이름 변경(비워 두면 기본 제목으로 복원)"],
            ["PaperManagementEditName"] = ["编辑名称", "Edit name", "名前を編集", "이름 편집"],
            ["PaperManagementSaveName"] = ["保存名称", "Save name", "名前を保存", "이름 저장"],
            ["PaperManagementMoveUp"] = ["上移一位", "Move up", "上へ移動", "위로 이동"],
            ["PaperManagementMoveDown"] = ["下移一位", "Move down", "下へ移動", "아래로 이동"],
            ["PaperManagementShown"] = ["已显示", "Shown", "表示中", "표시됨"],
            ["PaperManagementHidden"] = ["已隐藏", "Hidden", "非表示", "숨겨짐"],
            ["PaperManagementBackgroundLabel"] = ["背景", "Background", "背景", "배경"],
            ["PaperManagementTransparencyFollow"] = ["跟随全局", "Global", "全体設定", "전역"],
            ["PaperManagementTransparencyOn"] = ["透明", "Transparent", "透過", "투명"],
            ["PaperManagementTransparencyOff"] = ["实色", "Solid", "不透明", "불투명"],
            ["PaperManagementDragTip"] = ["按住拖动调整前后顺序", "Drag to reorder", "ドラッグして並び替え", "드래그하여 순서 변경"]
        };

    public static string Get(string key)
    {
        var uiCulture = UiLanguages.EffectiveUiCulture;
        var resource = Manager.GetString(key, uiCulture);
        if (resource != null)
        {
            return resource;
        }

        if (!Supplemental.TryGetValue(key, out var values))
        {
            return key;
        }

        return uiCulture.TwoLetterISOLanguageName switch
        {
            "en" => values[1],
            "ja" => values[2],
            "ko" => values[3],
            _ => values[0]
        };
    }

    public static string Format(string key, params object[] args)
    {
        return string.Format(UiLanguages.EffectiveCulture, Get(key), args);
    }
}

internal static class CopyTranslationStrings
{
    private static readonly ResourceManager Manager = new(
        "PaperTodo.Resources.CopyTranslationStrings",
        typeof(CopyTranslationStrings).Assembly);

    internal static string Get(string key) =>
        Manager.GetString(key, UiLanguages.EffectiveUiCulture) ?? key;
}

internal static class TelemetryStrings
{
    private static readonly ResourceManager Manager = new("PaperTodo.Resources.TelemetryStrings", typeof(TelemetryStrings).Assembly);

    public static string Get(string key)
    {
        return Manager.GetString(key, UiLanguages.EffectiveUiCulture) ?? key;
    }
}
