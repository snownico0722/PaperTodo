const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const test = require('node:test');

async function setup() {
  const todos = ['a', 'b'].map(paperId => ({
    paperId, paperTitle: paperId, id: 'same', text: 'same', done: false
  }));
  const actions = new Map();
  const updates = [];
  const errors = [];
  let reads = 0;
  let state, view, dispatch, changed;
  const host = {
    onEvent(callback) { dispatch = callback; },
    onHostEvent(types, callback) { changed = callback; },
    papers: { async postBody(id, message) { view = structuredClone(message); } },
    state: { async save(value) { state = structuredClone(value); } },
    todoActions: {
      async set(id, todoId, [action]) { actions.set(id, action.id); },
      async clear(id) { actions.delete(id); }
    },
    workspace: {
      async request(method, params) {
        if (method === 'todos.list') {
          reads++;
          return structuredClone(todos);
        }
        assert.equal(method, 'todos.update');
        updates.push(structuredClone(params));
        todos.find(item => item.paperId === params.paperId).done = params.done;
      }
    }
  };
  const flush = () => new Promise(resolve => setImmediate(resolve));
  async function start() {
    const context = vm.createContext({
      papertodo: host, console: { error: e => errors.push(e) }, setTimeout: setImmediate
    });
    for (const file of ['strings.js', 'runtime.js']) {
      const source = path.join(__dirname, '../../plugins/sample.in-progress.web/web', file);
      vm.runInContext(fs.readFileSync(source, 'utf8'), context);
    }
    dispatch({ type: 'initialize', state, uiLanguage: 'en', papers: [{ paperId: 'view' }] });
    await flush();
  }
  function click(paperId) {
    dispatch({ type: 'todoActionInvoked', action: { paperId, todoId: 'same', actionId: actions.get(paperId) } });
  }

  await start();
  return {
    host, todos, actions, updates, errors, start, click, flush,
    dispatch: msg => dispatch(msg), changed: () => changed(),
    get view() { return view; }, get state() { return state; }, get reads() { return reads; }
  };
}

test('In Progress keeps ordered references and completes only the selected source', async () => {
  const app = await setup();
  const { click, flush, actions, todos, start, updates, dispatch, changed } = app;
  click('b');
  click('a');
  click('a');
  await flush();
  assert.equal(actions.get('a'), 'remove');
  assert.deepEqual(app.view.rows.map(row => row.paperTitle), ['b', 'a']);
  todos[0].text = 'edited';
  await start();
  assert.equal(app.view.rows[1].text, 'edited');
  click('b');
  await flush();
  assert.equal(app.view.rows.length, 1);
  assert.deepEqual(updates, []);
  dispatch({ type: 'paperEvent', event: {
    kind: 'message', paperId: 'view', message: { type: 'done', key: app.view.rows[0].key }
  } });
  await flush();
  assert.deepEqual(updates, [{ paperId: 'a', todoId: 'same', done: true }]);
  assert.deepEqual(app.view.rows, []);
  click('b');
  await flush();
  todos.pop();
  changed();
  await flush();
  assert.deepEqual(app.state.keys, []);
  assert.equal(actions.size, 0);
});

test('a burst shares a snapshot and keeps tasks with only a link or reminder', async () => {
  const app = await setup();
  Object.assign(app.todos[0], { text: '', linkedPath: 'D:/folder/report.pdf' });
  Object.assign(app.todos[1], { text: ' ', reminderAt: '2027-01-01T00:00:00Z' });
  const before = app.reads;
  for (let i = 0; i < 100; i++) {
    app.click('a');
    app.click('b');
  }
  await app.flush();
  assert.equal(app.reads - before, 1);
  assert.deepEqual(app.view.rows.map(row => row.text), ['report.pdf', 'Untitled task']);
  app.todos[0].done = true;
  app.changed();
  await app.flush();
  assert.deepEqual(app.view.rows.map(row => row.paperTitle), ['b']);
  assert.deepEqual(app.updates, []);
});

test('failed saves and rejected completions leave the queue usable', async () => {
  const app = await setup();
  const save = app.host.state.save;
  app.host.state.save = async () => { throw Error('save failed'); };
  app.click('a');
  await app.flush();
  assert.equal(app.view.error, true);
  assert.equal(app.actions.get('a'), 'start');
  app.host.state.save = save;
  app.click('a');
  await app.flush();
  const request = app.host.workspace.request;
  app.host.workspace.request = async (method, params) => {
    if (method === 'todos.update') throw Error('update rejected');
    return request(method, params);
  };
  app.dispatch({ type: 'paperEvent', event: {
    kind: 'message', paperId: 'view', message: { type: 'done', key: app.view.rows[0].key }
  } });
  app.click('b');
  await app.flush();
  assert.deepEqual(app.errors.map(error => error.message), ['save failed', 'update rejected']);
  assert.deepEqual(app.view.rows.map(row => row.paperTitle), ['a', 'b']);
  assert.deepEqual(app.updates, []);
});
