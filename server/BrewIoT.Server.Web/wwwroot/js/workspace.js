const search = document.querySelector('#search');
const tabs = document.querySelectorAll('[data-filter]');
const entries = document.querySelectorAll('.entry');
function filter() {
    const status = document.querySelector('[aria-pressed=true]').dataset.filter;
    const query = search.value.trim().toLowerCase();
    let visible = 0;
    for (const entry of entries) {
        entry.hidden = Boolean(status && entry.dataset.status !== status)
            || !entry.querySelector('strong').textContent.toLowerCase().includes(query);
        if (!entry.hidden) visible++;
    }
    document.querySelector('#empty').hidden = visible > 0;
}
search.addEventListener('input', filter);
for (const tab of tabs) {
    tab.addEventListener('click', () => {
        for (const item of tabs) item.setAttribute('aria-pressed', String(tab === item));
        filter();
    });
}
for (const button of document.querySelectorAll('[data-open]')) {
    button.addEventListener('click', () => document.getElementById(button.dataset.open).showModal());
}
for (const button of document.querySelectorAll('[data-close]')) {
    button.addEventListener('click', () => {
        button.form.reset();
        button.closest('dialog').close();
    });
}
