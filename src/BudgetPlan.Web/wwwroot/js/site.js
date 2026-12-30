// Confirmation before destructive actions.
document.addEventListener('submit', e => {
    const message = e.target.dataset.confirm;
    if (message && !confirm(message)) e.preventDefault();
});

// Charts described by a JSON block next to a canvas.
document.querySelectorAll('[data-auto-month]').forEach(input => {
    input.addEventListener('change', () => {
        if (!input.value || !input.validity.valid) return;
        const category = input.form.querySelector('select[name="CategoryId"]');
        if (category) category.value = input.form.querySelector('[name="AppliedCategoryId"]').value;
        input.form.requestSubmit();
    });
});

document.querySelectorAll('[data-select-all]').forEach(input => {
    input.addEventListener('change', () => {
        Array.from(document.getElementById(input.dataset.selectAll).elements).filter(item => item.name === 'Ids').forEach(item => {
            item.checked = input.checked;
        });
    });
});

if (window.Chart) {
    const colors = ['#2c7658', '#a8cfaa', '#d1ae77', '#82aab0', '#9c9abd', '#d99582', '#84b798', '#d8c38b', '#a6b8aa', '#7b9c9a'];
    document.querySelectorAll('.chart-box').forEach(box => {
        const chart = JSON.parse(box.querySelector('script').textContent);
        const doughnut = chart.type === 'doughnut';
        new Chart(box.querySelector('canvas'), {
            type: chart.type,
            data: {
                labels: chart.labels,
                datasets: chart.series.map((s, i) => ({
                    label: s.label,
                    data: s.data,
                    type: s.type || chart.type,
                    stack: s.stack || (chart.stacked ? 'amounts' : undefined),
                    backgroundColor: doughnut ? colors : colors[i % colors.length],
                    borderColor: doughnut ? '#fff' : colors[i % colors.length],
                    borderWidth: doughnut ? 3 : 2,
                    borderRadius: doughnut ? 3 : 4,
                    tension: 0.3,
                    pointRadius: 3,
                    maxBarThickness: 38
                }))
            },
            options: {
                maintainAspectRatio: false,
                plugins: {
                    title: { display: true, text: chart.title, align: 'start', color: '#294437', font: { size: 14, weight: '600' }, padding: { bottom: 20 } },
                    legend: { labels: { color: '#74877b', usePointStyle: true, pointStyle: 'circle', boxWidth: 7, padding: 16 } }
                },
                scales: doughnut ? {} : {
                    x: { stacked: chart.stacked, grid: { display: false }, border: { display: false }, ticks: { color: '#91a096' } },
                    y: { stacked: chart.stacked, beginAtZero: true, grid: { color: '#eff3ef' }, border: { display: false, dash: [4, 4] }, ticks: { color: '#91a096' } }
                }
            }
        });
    });
}

// Choosing an account or card selects its currency.
document.querySelectorAll('select[data-sets-currency]').forEach(select => {
    select.addEventListener('change', () => {
        const currency = select.selectedOptions[0]?.dataset.currency;
        const target = select.form.querySelector('select[data-currency-field]');
        if (currency && target) {
            target.value = currency;
            target.dispatchEvent(new Event('change', { bubbles: true }));
        }
    });
});

function initializeMoney(input) {
    if (input.dataset.moneyInitialized) return;
    input.dataset.moneyInitialized = 'true';
    const wrapper = document.createElement('div');
    wrapper.className = 'money-input';
    input.before(wrapper);
    wrapper.append(input);
    const display = document.createElement('span');
    display.className = 'money-display';
    display.setAttribute('aria-hidden', 'true');
    wrapper.append(display);

    const update = () => {
        const value = input.value;
        if (!value || !Number.isFinite(Number(value))) {
            display.textContent = '';
            display.hidden = true;
            return;
        }
        const currency = input.dataset.moneyCurrency
            || input.form.querySelector('select[name="Input.Currency"]')?.value
            || input.form.querySelector('[data-money-account]')?.selectedOptions[0]?.dataset.currency
            || input.form.querySelector('[data-money-institution]')?.selectedOptions[0]?.dataset.currency;
        let raw = value;
        if (/[eE]/.test(raw)) {
            const [mantissa, exponent] = raw.toLowerCase().split('e');
            if (Math.abs(Number(exponent)) > 30) {
                display.textContent = currency ? `${raw} ${currency}` : raw;
                display.hidden = document.activeElement === input;
                return;
            }
            const negative = mantissa.startsWith('-');
            const [whole, fraction = ''] = mantissa.replace('-', '').split('.');
            const digits = whole + fraction;
            const point = whole.length + Number(exponent);
            raw = (negative ? '-' : '') + (point <= 0
                ? `0.${'0'.repeat(-point)}${digits}`
                : point >= digits.length
                    ? digits + '0'.repeat(point - digits.length)
                    : `${digits.slice(0, point)}.${digits.slice(point)}`);
        }
        const [whole, fraction = ''] = raw.split('.');
        const formatted = `${whole.replace(/\B(?=(\d{3})+(?!\d))/g, ',')}.${fraction.padEnd(2, '0')}`;
        display.textContent = currency ? `${formatted} ${currency}` : formatted;
        display.hidden = document.activeElement === input;
    };
    input.addEventListener('focus', update);
    input.addEventListener('blur', update);
    input.addEventListener('input', update);
    input.form.addEventListener('change', update);
    update();
}

document.querySelectorAll('input[data-money]').forEach(initializeMoney);

// Expense form: show the card or account picker that applies to the payment method.
const method = document.querySelector('select[data-payment-method]');
if (method) {
    const toggle = () => {
        const groups = { card: method.value === 'CreditCard', account: method.value === 'DebitCard' || method.value === 'BankTransfer' };
        for (const [name, visible] of Object.entries(groups)) {
            const group = document.querySelector(`[data-method-group="${name}"]`);
            group.hidden = !visible;
            if (!visible) group.querySelector('select').value = '';
        }
    };
    method.addEventListener('change', toggle);
    toggle();
}

// Expense form: split the payment between other people.
const shares = document.querySelector('#shares');
if (shares) {
    const rows = () => [...shares.querySelectorAll('.share-row')];
    document.querySelector('#add-share').addEventListener('click', () => {
        const html = document.querySelector('#share-template').innerHTML.replaceAll('__index__', rows().length);
        shares.insertAdjacentHTML('beforeend', html);
        shares.querySelectorAll('input[data-money]').forEach(initializeMoney);
    });
    shares.addEventListener('click', e => {
        if (!e.target.matches('.remove-share')) return;
        // Rows stay in place so the field indexes remain contiguous; a blank row is ignored by the server.
        const row = e.target.closest('.share-row');
        row.querySelectorAll('input:not([type=hidden])').forEach(i => i.value = '');
        row.hidden = true;
    });
    const split = includeMe => {
        const total = Math.round(parseFloat(document.querySelector('#Input_Amount').value || '0') * 100);
        const active = rows().filter(r => !r.hidden && r.querySelector('.share-name').value.trim());
        if (!active.length || total <= 0) return;
        const each = Math.floor(total / (active.length + (includeMe ? 1 : 0)));
        // Leftover cents go to the user's own part, or to the first people when the user has none.
        let extra = includeMe ? 0 : total - each * active.length;
        active.forEach(r => {
            const input = r.querySelector('.share-amount');
            input.value = ((each + (extra-- > 0 ? 1 : 0)) / 100).toFixed(2);
            input.dispatchEvent(new Event('input', { bubbles: true }));
        });
    };
    document.querySelector('#split-with-me').addEventListener('click', () => split(true));
    document.querySelector('#split-others').addEventListener('click', () => split(false));
}
