(() => {
    const rows = JSON.parse(document.getElementById('occupation-data').textContent);
    const container = document.getElementById('occupation-chart');
    const panel = document.getElementById('relatorio');
    const button = document.getElementById('expand-occupation');
    const chart = echarts.init(container, null, {renderer: 'svg'});
    chart.setOption({
        color: ['#4f46e5','#0f766e','#92400e'],
        tooltip: {trigger: 'axis'}, legend: {bottom: 0},
        grid: {left: 46, right: 16, top: 34, bottom: 70},
        xAxis: {type: 'category', data: rows.map(r => r.label)},
        yAxis: {type: 'value', name: 'Horas'},
        series: [
            {type: 'bar', name: 'Planejado', data: rows.map(r => r.planned)},
            {type: 'bar', name: 'Apontado', data: rows.map(r => r.logged)},
            {type: 'line', name: 'Capacidade', data: rows.map(r => r.capacity)}
        ]
    });
    chart.on('click', event => {
        const url = rows[event.dataIndex]?.url;
        if (url) window.location.assign(url);
    });
    const observer = new ResizeObserver(() => chart.resize());
    observer.observe(container);
    function expand(open) {
        panel.classList.toggle('occupation-expanded', open);
        button.setAttribute('aria-expanded', String(open));
        button.textContent = open ? 'Restaurar relatório' : 'Expandir relatório';
        if (!open) button.focus();
    }
    button.addEventListener('click', () => expand(button.getAttribute('aria-expanded') !== 'true'));
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' && button.getAttribute('aria-expanded') === 'true') expand(false);
    });
})();
