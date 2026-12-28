const REFRESH_MS = 2000;
const HISTORY_MS = 5 * 60 * 1000;

const FAULT_NAMES = {
  Overload: 'Overload',
  PhaseLoss: 'Phase loss',
  PhaseImbalance: 'Phase imbalance',
  HighTemperature: 'High temperature',
  Offline: 'Offline',
};

const $ = (selector, root = document) => root.querySelector(selector);

function element(tag, text = '', className = '') {
  const node = document.createElement(tag);
  node.textContent = text;
  node.className = className;
  return node;
}

async function refresh() {
  try {
    const response = await fetch('/api/dashboard');
    if (!response.ok) throw new Error(`Dashboard returned ${response.status}`);
    render(await response.json());
  } catch (error) {
    console.error(error);
    $('#summary').textContent = 'Can’t reach the service. These readings may be out of date.';
    $('#summary').className = 'has-fault';
  }
}

function render({ generatedAt, motors, recentAlerts }) {
  const now = new Date(generatedAt);
  const troubled = motors.filter((status) => status.activeAlerts.length > 0).length;

  $('#summary').textContent = troubled ? `${troubled} of ${motors.length} motors need attention` : 'No active faults';
  $('#summary').className = troubled ? 'has-fault' : '';
  $('#updated').textContent = `Updated ${now.toLocaleTimeString()}`;

  $('#motors').replaceChildren(...motors.map((status) => renderMotor(status, now)));

  const names = Object.fromEntries(motors.map(({ motor }) => [motor.id, motor.name]));
  $('#alerts').replaceChildren(...recentAlerts.map((alert) => renderAlert(alert, names)));
}

function renderMotor({ motor, state, latest, history, activeAlerts }, now) {
  const card = $('#motor-template').content.cloneNode(true).firstElementChild;
  card.classList.add(state.replace(' ', '-'));
  $('h2', card).textContent = motor.name;
  $('.location', card).textContent = motor.location;
  $('.state', card).textContent = state[0].toUpperCase() + state.slice(1);

  if (latest) {
    const limit = motor.ratedAmps * motor.serviceFactor;
    const highest = Math.max(latest.ampsA, latest.ampsB, latest.ampsC);
    const phaseLost = activeAlerts.some((alert) => alert.kind === 'PhaseLoss');
    $('.phases', card).append(
      ...['A', 'B', 'C'].map((phase) => {
        const amps = latest[`amps${phase}`];
        return renderPhase(phase, amps, limit, phaseLost && amps < highest / 10);
      }),
    );

    $('.chart-label', card).textContent = `Average current, last 5 minutes. Limit ${limit.toFixed(1)} A`;
    drawChart($('svg', card), history, limit, now);

    const temperature = $('.temperature', card);
    temperature.textContent = `Windings ${latest.temperatureC.toFixed(0)} °C, limit ${motor.maxTemperatureC.toFixed(0)} °C`;
    temperature.classList.toggle('hot', latest.temperatureC > motor.maxTemperatureC);
  }

  $('.faults', card).append(
    ...activeAlerts.map((alert) => element('li', `${FAULT_NAMES[alert.kind]}: ${alert.message}`)),
  );
  return card;
}

function renderPhase(phase, amps, limit, lost) {
  // The bar's full width is 1.5 times the limit, which leaves room to show an overload.
  const share = (value) => `${Math.min(100, (value / (limit * 1.5)) * 100)}%`;
  const bar = element('div', '', 'bar');
  bar.style.setProperty('--limit', share(limit));
  bar.classList.toggle('over', amps > limit);
  bar.classList.toggle('lost', lost);
  const fill = element('i');
  fill.style.width = share(amps);
  bar.append(fill);

  const row = element('div', '', 'phase');
  row.append(element('dt', phase), bar, element('dd', `${amps.toFixed(1)} A`));
  return row;
}

function drawChart(svg, history, limit, now) {
  svg.setAttribute('aria-label', 'Average current over the last five minutes');
  const top = limit * 1.5;
  let line = [];
  let previous = null;
  const lines = [line];
  for (const reading of history) {
    const time = new Date(reading.recordedAt).getTime();
    // Leave a gap where readings are missing instead of drawing a line across it.
    if (previous && time - previous > 12_000) lines.push((line = []));
    previous = time;

    const amps = (reading.ampsA + reading.ampsB + reading.ampsC) / 3;
    const x = 300 * (1 - (now - time) / HISTORY_MS);
    const y = 70 * (1 - Math.min(1, amps / top));
    line.push(`${Math.max(0, x).toFixed(1)},${y.toFixed(1)}`);
  }
  for (const points of lines) {
    const polyline = document.createElementNS('http://www.w3.org/2000/svg', 'polyline');
    polyline.setAttribute('points', points.join(' '));
    svg.append(polyline);
  }
}

function renderAlert(alert, names) {
  const opened = new Date(alert.openedAt);
  const row = element('tr');
  row.append(
    element('td', opened.toLocaleTimeString()),
    element('td', names[alert.motorId]),
    element('td', FAULT_NAMES[alert.kind]),
    element('td', alert.message),
    alert.closedAt
      ? element('td', `${Math.round((new Date(alert.closedAt) - opened) / 1000)} s`)
      : element('td', 'Active', 'active'),
  );
  return row;
}

refresh();
setInterval(refresh, REFRESH_MS);
