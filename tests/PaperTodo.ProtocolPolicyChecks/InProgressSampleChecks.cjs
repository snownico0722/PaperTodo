const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const test = require('node:test');

test('In Progress keeps ordered references and completes only the selected source', async () => {
  const todos = ['a', 'b'].map(paperId => ({
    paperId, paperTitle: paperId, id: 'same', text: 'same', done: false
  }));
  const actions = new Map();
  const updates = [];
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
        if (method === 'todos.list') return structuredClone(todos);
        assert.equal(method, 'todos.update');
        updates.push(structuredClone(params));
        todos.find(item => item.paperId === params.paperId).done = params.done;
      }
    }
  };
  const flush = () => new Promise(resolve => setImmediate(resolve));
  async function start() {
    const context = vm.createContext({ papertodo: host, console, setTimeout: setImmediate, clearTimeout: clearImmediate });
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
  click('b');
  click('a');
  click('a');
  await flush();
  assert.equal(actions.get('a'), 'remove');
  assert.deepEqual(view.rows.map(row => row.paperTitle), ['b', 'a']);
  todos[0].text = 'edited';
  await start();
  assert.equal(view.rows[1].text, 'edited');
  click('b');
  await flush();
  assert.equal(view.rows.length, 1);
  assert.deepEqual(updates, []);
  dispatch({ type: 'paperEvent', event: {
    kind: 'message', paperId: 'view', message: { type: 'done', key: view.rows[0].key }
  } });
  await flush();
  assert.deepEqual(updates, [{ paperId: 'a', todoId: 'same', done: true }]);
  assert.deepEqual(view.rows, []);
  click('b');
  await flush();
  todos.pop();
  changed();
  await flush();
  assert.deepEqual(state.keys, []);
  assert.equal(actions.size, 0);
});
