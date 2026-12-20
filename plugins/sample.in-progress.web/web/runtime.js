// Only the runtime writes membership. The source papers own text and completion.
const published = new Map();
let selected = new Set();
let bodyId, labels, refreshTimer;
let pendingBatch;
let pending = Promise.resolve();

function keyOf(paperId, todoId) {
  return JSON.stringify([paperId, todoId]);
}

function action(active) {
  return {
    id: active ? 'remove' : 'start',
    text: active ? labels.remove : labels.start,
    toolTip: active ? labels.removeHint : labels.addHint,
    icon: {
      kind: 'svgPath', renderMode: 'stroke', strokeWidth: 1.5,
      value: active ? 'M2,8 L14,8' : 'M3,3 L8,8 3,13 M9,3 L14,8 9,13'
    }
  };
}

async function syncActions(open) {
  for (const key of published.keys()) {
    if (open.has(key)) continue;
    await papertodo.todoActions.clear(...JSON.parse(key));
    published.delete(key);
  }
  for (const [key, todo] of open) {
    const active = selected.has(key);
    if (published.get(key) === active) continue;
    try {
      await papertodo.todoActions.set(todo.paperId, todo.id, [action(active)]);
      published.set(key, active);
    } catch (error) {
      // A row may disappear between the snapshot and the host rendering its action.
      if (error.code !== 'todo_not_found') throw error;
    }
  }
}

async function refresh(batch) {
  const todos = await papertodo.workspace.request('todos.list', { includeBlank: false });
  const open = new Map();
  for (const todo of todos) {
    // The host already excludes placeholders. Links and reminders can have no text.
    if (!todo.done) open.set(keyOf(todo.paperId, todo.id), todo);
  }

  const next = new Set([...selected].filter(key => open.has(key)));
  for (const { type, key } of batch) {
    if (type === 'start' && open.has(key)) next.add(key);
    if (type === 'remove') next.delete(key);
    if (type === 'done' && next.has(key)) {
      const todo = open.get(key);
      await papertodo.workspace.request('todos.update', {
        paperId: todo.paperId, todoId: todo.id, done: true
      });
      next.delete(key);
      open.delete(key);
    }
  }

  const previous = [...selected];
  const keys = [...next];
  if (keys.length !== previous.length || keys.some((key, i) => previous[i] !== key)) {
    await papertodo.state.save({ keys });
    selected = next;
  }
  if (bodyId) {
    const rows = keys.map(key => {
      const todo = open.get(key);
      const file = todo.linkedPath?.split(/[\\/]/).filter(Boolean).pop();
      const text = todo.text?.trim() || file || labels.untitled;
      return { key, paperTitle: todo.paperTitle, text };
    });
    await papertodo.papers.postBody(bodyId, { rows });
  }
  await syncActions(open);
}

function enqueue(command) {
  // Share one snapshot for queued selections. Keep source writes in their own
  // transaction so a rejected completion cannot discard other selections.
  if (pendingBatch && command?.type !== 'done') {
    if (command) pendingBatch.push(command);
    return;
  }
  const batch = command ? [command] : [];
  pendingBatch = command?.type === 'done' ? undefined : batch;
  pending = pending.then(() => {
    if (pendingBatch === batch) pendingBatch = undefined;
    return refresh(batch);
  }).catch(async error => {
    console.error(error);
    if (bodyId) await papertodo.papers.postBody(bodyId, { error: true }).catch(console.error);
  });
}

papertodo.onEvent(message => {
  if (message.type === 'initialize') {
    labels = strings(message.uiLanguage);
    selected = new Set(message.state?.keys || []);
    bodyId = message.papers[0]?.paperId;
    papertodo.onHostEvent([
      'todo.created', 'todo.changed', 'todo.deleted', 'paper.changed', 'paper.deleted'
    ], () => {
      refreshTimer ??= setTimeout(() => {
        refreshTimer = undefined;
        enqueue();
      }, 80);
    });
    enqueue();
  } else if (message.type === 'todoActionInvoked') {
    const { actionId, paperId, todoId } = message.action;
    enqueue({ type: actionId, key: keyOf(paperId, todoId) });
  } else if (message.type === 'paperEvent' && message.event.kind === 'message') {
    bodyId = message.event.paperId;
    enqueue(message.event.message);
  }
});
