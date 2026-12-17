document.addEventListener('DOMContentLoaded', () => {
    const chart = document.getElementById('scheduleChart');
    const empty = document.getElementById('scheduleEmptyState');
    const payload = document.getElementById('scheduleData');
    const gantt = window.gantt;

    if (!chart || !empty || !payload) return;
    if (!gantt) {
        empty.textContent = 'Não foi possível carregar a linha do tempo. Recarregue a página.';
        return;
    }

    const { from, to, projects } = JSON.parse(payload.textContent);
    if (!projects.length) return;

    const projectFilter = document.getElementById('scheduleProjectFilter');
    const personFilter = document.getElementById('schedulePersonFilter');
    const riskFilter = document.getElementById('scheduleRiskFilter');
    const advanced = document.getElementById('scheduleAdvanced');
    const criticalOnly = document.getElementById('scheduleCriticalFilter');
    const scaleButtons = [...document.querySelectorAll('[data-schedule-scale]')];
    const filters = [projectFilter, personFilter, riskFilter, criticalOnly];
    const scaleControls = document.getElementById('scheduleScaleControls');
    const todayLink = document.getElementById('scheduleToday');
    const counters = [
        [document.getElementById('visibleOverdueCount'), 'isOverdue'],
        [document.getElementById('visibleBlockedCount'), 'isBlocked'],
        [document.getElementById('visibleCriticalCount'), 'isCritical']
    ];

    const parseDay = value => {
        const [year, month, day] = value.split('-').map(Number);
        return new Date(year, month - 1, day);
    };
    const formatDay = new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: '2-digit' }).format;
    const formatMonth = new Intl.DateTimeFormat('pt-BR', { month: 'short' }).format;
    const formatMonthYear = new Intl.DateTimeFormat('pt-BR', { month: 'short', year: 'numeric' }).format;
    const today = new Date();
    today.setHours(0, 0, 0, 0);
    const firstDay = parseDay(from);
    const lastDay = parseDay(to);
    const todayInRange = today >= firstDay && today <= lastDay;
    const endOfDay = date => new Date(date.getFullYear(), date.getMonth(), date.getDate() + 1);
    const safeText = value => {
        const element = document.createElement('div');
        element.textContent = value ?? '';
        return element.innerHTML;
    };

    const projectKey = id => 'project-' + id;
    const tasks = projects.flatMap(project => project.tasks.map(task => ({ ...task, parent: projectKey(project.id), boardId: project.id })));
    const visible = new Set();
    const status = task => {
        if (task.isBlocked) return ['blocked', 'Bloqueada'];
        if (task.isOverdue) return ['overdue', 'Atrasada'];
        if (advanced.open && task.isCritical) return ['critical', 'Caminho crítico'];
        if (task.isDone) return ['done', 'Concluída'];
        return ['planned', 'Planejada'];
    };

    const taskDetails = task => {
        const dates = formatDay(parseDay(task.start)) + ' a ' + formatDay(parseDay(task.end));
        return [task.title, task.assignee || 'Sem responsável', dates, status(task)[1]].join(' · ');
    };

    gantt.plugins({ keyboard_navigation: true });
    gantt.i18n.setLocale('pt');
    Object.assign(gantt.config, {
        readonly: true,
        show_progress: false,
        show_links: false,
        scale_height: 60,
        row_height: 49,
        bar_height: 19,
        min_column_width: 98,
        scroll_on_click: false,
        start_date: firstDay,
        end_date: endOfDay(lastDay),
        columns: [{
            name: 'text',
            label: 'Projeto e entrega',
            tree: true,
            width: '*',
            template: task => {
                if (!task.url) return '<strong class="schedule-project-title">' + safeText(task.title) + ' (' + tasks.filter(item => item.parent === task.id && visible.has(item.id)).length + ')</strong>';
                const link = document.createElement('a');
                link.className = 'schedule-task-link';
                link.href = task.url;
                link.title = taskDetails(task);
                link.textContent = task.title;
                return link.outerHTML + '<span class="schedule-assignee">' + safeText(task.assignee || 'Sem responsável') + ' · ' + safeText(formatDay(parseDay(task.start)) + '–' + formatDay(parseDay(task.end))) + '</span>';
            }
        }]
    });
    gantt.config.grid_width = window.matchMedia('(max-width: 640px)').matches ? 210 : 420;

    const scales = {
        week: [
            { unit: 'week', step: 1, format: formatDay },
            { unit: 'day', step: 1, format: formatDay }
        ],
        month: [
            { unit: 'month', step: 1, format: formatMonthYear },
            { unit: 'day', step: 1, format: date => String(date.getDate()).padStart(2, '0') }
        ],
        quarter: [
            { unit: 'month', step: 1, format: formatMonthYear },
            { unit: 'week', step: 1, format: formatDay }
        ]
    };
    const setScale = mode => {
        gantt.config.scales = scales[mode];
        gantt.config.min_column_width = mode === 'week' ? 100 : mode === 'month' ? 36 : 85;
        scaleButtons.forEach(button => button.setAttribute('aria-pressed', String(button.dataset.scheduleScale === mode)));
    };
    setScale('month');

    gantt.templates.task_class = (_start, _end, task) => task.url ? 'schedule-bar-' + status(task)[0] : 'schedule-bar-project';
    gantt.templates.grid_row_class = (_start, _end, task) => task.url ? '' : 'schedule-project-row';
    gantt.templates.task_row_class = gantt.templates.grid_row_class;
    gantt.templates.task_text = (_start, _end, task) => {
        const label = document.createElement('span');
        label.className = 'schedule-bar-tooltip';
        label.title = task.url ? taskDetails(task) : task.title;
        return label.outerHTML;
    };

    const renderToday = () => {
        const timeline = chart.querySelector('.gantt_data_area');
        if (!todayInRange || !timeline) return;
        let marker = timeline.querySelector('.schedule-today-marker');
        if (!marker) {
            marker = document.createElement('div');
            marker.className = 'schedule-today-marker';
            marker.setAttribute('aria-hidden', 'true');
            marker.append(document.createElement('span'));
            marker.firstChild.textContent = 'Hoje';
            timeline.append(marker);
        }
        marker.style.left = gantt.posFromDate(today) + 'px';
    };
    gantt.attachEvent('onGanttRender', renderToday);
    gantt.attachEvent('onDataRender', renderToday);
    gantt.attachEvent('onBeforeTaskDisplay', id => visible.has(id));
    gantt.attachEvent('onTaskClick', (id, event) => {
        const task = gantt.getTask(id);
        if (!task.url || !event.target.closest('.gantt_task_line')) return true;
        window.location.assign(task.url);
        return false;
    });

    const matches = task => {
        if (projectFilter.value && task.boardId !== projectFilter.value) return false;
        if (personFilter.value && (task.assigneeId || 'unassigned') !== personFilter.value) return false;
        if (advanced.open && criticalOnly.checked && !task.isCritical) return false;
        if (riskFilter.value === 'attention') return task.isOverdue || task.isBlocked;
        if (riskFilter.value === 'overdue') return task.isOverdue;
        if (riskFilter.value === 'blocked') return task.isBlocked;
        return true;
    };

    const updateFilter = () => {
        visible.clear();
        const filtered = tasks.filter(matches);
        const parentKeys = new Set(filtered.map(task => task.parent));
        filtered.forEach(task => visible.add(task.id));
        parentKeys.forEach(key => visible.add(key));
        document.getElementById('visibleScheduleCount').textContent = filtered.length;
        document.getElementById('visibleProjectCount').textContent = parentKeys.size;
        counters.forEach(([element, field]) => {
            element.textContent = filtered.filter(task => task[field]).length;
        });
        empty.textContent = 'Nenhuma entrega corresponde aos filtros.';
        empty.classList.toggle('hidden', filtered.length > 0);
        chart.classList.toggle('hidden', filtered.length === 0);
        return filtered.length > 0;
    };
    const refresh = () => {
        const wasHidden = chart.classList.contains('hidden');
        if (!updateFilter()) return;
        if (wasHidden) gantt.setSizes();
        gantt.refreshData();
    };

    scaleControls.classList.replace('hidden', 'inline-flex');
    updateFilter();
    gantt.init(chart);
    const chartRows = projects.map(project => ({
        id: projectKey(project.id),
        title: project.name,
        text: safeText(project.name),
        type: gantt.config.types.project,
        open: false
    })).concat(tasks.map(task => ({
        ...task,
        text: safeText(task.title),
        start_date: parseDay(task.start),
        end_date: endOfDay(parseDay(task.end))
    })));
    gantt.parse({ data: chartRows });

    document.getElementById('scheduleFit').addEventListener('click', () => {
        const filtered = tasks.filter(matches);
        if (!filtered.length) return;
        const start = new Date(Math.min(...filtered.map(task => parseDay(task.start))));
        const end = new Date(Math.max(...filtered.map(task => parseDay(task.end))));
        const days = Math.round((end - start) / 86400000) + 1;
        setScale(days <= 14 ? 'week' : days <= 45 ? 'month' : 'quarter');
        gantt.render();
        gantt.showDate(start);
    });

    filters.forEach(filter => filter.addEventListener('change', refresh));
    advanced.addEventListener('toggle', () => {
        if (!advanced.open) criticalOnly.checked = false;
        refresh();
    });
    document.getElementById('clearScheduleFilters').addEventListener('click', () => {
        [projectFilter, personFilter, riskFilter].forEach(filter => { filter.value = ''; });
        criticalOnly.checked = false;
        refresh();
    });
    scaleButtons.forEach(button => button.addEventListener('click', () => {
        const mode = button.dataset.scheduleScale;
        if (button.getAttribute('aria-pressed') === 'true') return;
        const anchorDate = gantt.dateFromPos(gantt.getScrollState().x);
        setScale(mode);
        gantt.render();
        if (anchorDate) gantt.showDate(anchorDate);
    }));
    todayLink.addEventListener('click', event => {
        if (todayInRange && !chart.classList.contains('hidden')) {
            event.preventDefault();
            gantt.showDate(today);
        }
    });
});
