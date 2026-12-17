(() => {
    const grid = document.querySelector('#activity-grid');
    const message = document.querySelector('#grid-message');
    let busy = false;
    async function save(values, onFailure) {
        if (busy) return;
        busy = true;
        grid.inert = true;
        message.textContent = 'Salvando…';
        const body = new URLSearchParams(values);
        body.set('__RequestVerificationToken', document.querySelector('[name="__RequestVerificationToken"]').value);
        try {
            const response = await fetch(grid.dataset.url, { method: 'POST', body });
            if (!response.ok || response.redirected) {
                throw new Error(response.status === 400 ? (await response.text()).slice(0, 300) : 'Não foi possível salvar. Atualize a página e tente novamente.');
            }
            if (values.field === 'create' || values.field === 'team' || values.field === 'responsible' || values.field === 'project') {
                location.reload();
                return;
            }
            const result = await response.json();
            const row = grid.querySelector('[data-id="' + values.id + '"]');
            row.dataset.version = result.version;
            const input = row.querySelector('[data-field="' + values.field + '"]');
            input.dataset.original = input.value;
            message.textContent = 'Alteração salva.';
            grid.inert = false;
            busy = false;
        } catch (error) {
            onFailure();
            message.textContent = error.message;
            grid.inert = false;
            busy = false;
        }
    }
    grid.addEventListener('focusin', event => {
        if (event.target.dataset.field) event.target.dataset.original = event.target.value;
    });
    grid.addEventListener('keydown', event => {
        const input = event.target;
        if (!input.dataset.field) return;
        if (event.key === 'Escape') input.value = input.dataset.original;
        if (event.key === 'Enter' && input.tagName === 'INPUT') input.blur();
    });
    grid.addEventListener('change', event => {
        const input = event.target;
        if (!input.dataset.field) return;
        const row = input.closest('tr');
        save({ id: row.dataset.id, version: row.dataset.version, field: input.dataset.field, value: input.value },
            () => { input.value = input.dataset.original; });
    });
    grid.addEventListener('submit', event => {
        event.preventDefault();
        const form = event.target;
        const tab = grid.dataset.tab;
        save({ field: 'create', value: form.elements.title.value, month: form.dataset.month,
            board: document.querySelector('#grid-board').value, team: tab === 'mine' ? '' : tab,
            mine: String(tab === 'mine') }, () => form.elements.title.focus());
    });
})();
