const list = document.querySelector('ul');
const empty = document.querySelector('p');
const retry = document.querySelector('#retry');
let labels;

function showError() {
  list.inert = false;
  empty.hidden = true;
  retry.hidden = false;
}

function send(type, key) {
  list.inert = true;
  papertodo.runtime.post({ type, key }).catch(showError);
}

retry.onclick = () => send('refresh');

function button(type, title, row) {
  const control = document.createElement('button');
  control.className = type;
  control.title = title;
  control.setAttribute('aria-label', title + ' ' + row.text);
  control.onclick = () => send(type, row.key);
  return control;
}

function render(rows) {
  retry.hidden = true;
  empty.hidden = rows.length > 0;
  list.inert = false;
  list.replaceChildren(...rows.map(row => {
    const item = document.createElement('li');
    const content = document.createElement('div');
    const source = document.createElement('small');
    source.textContent = row.paperTitle;
    content.append(row.text, source);
    const remove = button('remove', labels.removeHint, row);
    remove.textContent = '×';
    item.append(button('done', labels.done, row), content, remove);
    return item;
  }));
}

papertodo.onEvent(message => {
  if (message.theme) {
    const theme = message.theme;
    const style = document.documentElement.style;
    style.fontFamily = JSON.stringify(theme.fontFamily || 'system-ui');
    style.fontSize = 16 * (theme.fontScale || 1) + 'px';
    style.setProperty('--text', theme.textColor);
    style.setProperty('--weak', theme.weakTextColor);
    style.setProperty('--border', theme.borderColor);
    style.setProperty('--accent', theme.accentColor);
  }
  if (message.type === 'initialize') {
    labels = strings(message.uiLanguage);
    empty.textContent = labels.empty;
    retry.textContent = labels.retry;
    send('refresh');
  } else if (message.type === 'runtimeMessage' && labels) {
    if (message.payload.error) showError();
    else render(message.payload.rows);
  }
});
