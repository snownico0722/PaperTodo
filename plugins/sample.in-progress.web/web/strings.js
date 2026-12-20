function strings(language) {
  const translations = {
    zh: ['推进', '移出', '加入正在推进', '从正在推进移出', '完成原待办', '点击待办旁的「推进」加入这里', '操作失败，点击刷新', '未命名待办'],
    en: ['Start', 'Remove', 'Add to In Progress', 'Remove from In Progress', 'Complete original task', 'Click Start next to a task to add it here.', 'Action failed. Click to refresh.', 'Untitled task'],
    ja: ['開始', '外す', '進行中に追加', '進行中から外す', '元のタスクを完了', 'タスク横の「開始」で追加できます。', '失敗しました。クリックして更新', '無題のタスク'],
    ko: ['시작', '제외', '진행 중에 추가', '진행 중에서 제외', '원래 할 일 완료', '할 일 옆의 시작을 눌러 추가하세요.', '실패했습니다. 눌러서 새로 고침하세요.', '제목 없는 할 일']
  };
  const [start, remove, addHint, removeHint, done, empty, retry, untitled] =
    translations[language?.slice(0, 2)] || translations.en;
  return { start, remove, addHint, removeHint, done, empty, retry, untitled };
}
