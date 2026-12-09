(() => {
  const win = document.getElementById('app');
  if (!win) return;

  const demo = win.closest('.demo');
  const $ = (s) => win.querySelector(s);
  const scaleBox = win.parentElement;
  const power = $('.xw__power');
  const pStatus = $('.xw__pstatus');
  const pTimer = $('.xw__ptimer');
  const pHint = $('.xw__phint');
  const steps = $('.xw__steps');
  const lines = $('.xw__lines');
  const view = $('.xw__view');
  const last = $('.xw__last');
  const logBtn = $('.xw__logbar');
  const more = $('.xw__more span');
  const stat = (k) => $(`[data-stat="${k}"]`);
  const dot = (k) => $(`[data-dot="${k}"]`);
  const yt = demo.querySelector('.yt');
  const video = demo.querySelector('.yt__video');
  const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const VIDEO = video.canPlayType('video/webm; codecs="av01.0.05M.08"') ? 'media/demo.webm' : 'media/demo.mp4';

  let lastW = 0;
  new ResizeObserver(([e]) => {
    const w = e.contentRect.width;
    if (w === lastW) return;
    lastW = w;
    requestAnimationFrame(() => scaleBox.style.setProperty('--s', Math.min(1, w / 880)));
  }).observe(scaleBox);

  let on = false;
  let videoVisible = false;
  function syncVideo() {
    if (on && videoVisible && !document.hidden && !reduced) {
      if (!video.getAttribute('src')) video.src = VIDEO;
      if (video.paused) video.play().catch(() => {});
    } else if (!video.paused) {
      video.pause();
    }
  }
  new IntersectionObserver(([e]) => { videoVisible = e.isIntersecting; syncVideo(); }, { threshold: 0.01 }).observe(video);

  const now = () => new Date().toLocaleTimeString('ru-RU');

  function log(text, type = '') {
    const t = now();
    const row = document.createElement('div');
    row.innerHTML = `<span class="t">${t}</span><span class="${type}">${text}</span>`;
    lines.appendChild(row);
    while (lines.childElementCount > 60) lines.firstElementChild.remove();
    view.scrollTop = view.scrollHeight;
    last.className = 'xw__last' + (type ? ' ' + type : '');
    last.querySelector('.t').textContent = t;
    last.querySelector('.m').textContent = row.lastElementChild.textContent;
  }

  function step(text, type = '') {
    const li = document.createElement('li');
    li.textContent = text;
    if (type) li.className = type;
    steps.appendChild(li);
    while (steps.childElementCount > 5) steps.firstElementChild.remove();
    const items = [...steps.children];
    items.forEach((el, i) => el.style.setProperty('--o', [1, .78, .58, .42, .3][items.length - 1 - i]));
  }

  let seconds = 0;
  let timer = 0;
  const pad = (n) => String(n).padStart(2, '0');
  const clock = () => `${pad(Math.floor(seconds / 3600))}:${pad(Math.floor(seconds / 60) % 60)}:${pad(seconds % 60)}`;
  function runTimer(start) {
    clearInterval(timer);
    seconds = 0;
    pTimer.textContent = clock();
    if (!start) return;
    timer = setInterval(() => {
      if (document.hidden) return;
      seconds++;
      pTimer.textContent = clock();
    }, 1000);
  }

  function countTo(el, to, unit) {
    const decimals = to % 1 ? 1 : 0;
    if (reduced) { el.innerHTML = `${to.toFixed(decimals)} <i>${unit}</i>`; return; }
    let start = 0;
    const tick = (t) => {
      if (!start) start = t;
      const k = Math.min(1, Math.max(0, (t - start) / 700));
      el.innerHTML = `${(to * (1 - Math.pow(1 - k, 3))).toFixed(decimals)} <i>${unit}</i>`;
      if (k < 1) requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  }

  const LABELS = {
    off: ['Включить', 'нажмите, чтобы начать', 'Включить: запустить демонстрацию NetFix'],
    connecting: ['Подключение…', 'нажмите, чтобы отменить', 'Отменить запуск демонстрации NetFix'],
    on: ['Подключено', 'нажмите, чтобы выключить', 'Выключить демонстрацию NetFix'],
  };

  function setState(state) {
    const wasOn = win.dataset.state === 'on';
    win.dataset.state = state;
    on = state === 'on';
    demo.classList.toggle('is-on', on);
    power.setAttribute('aria-pressed', String(on));
    const [label, hint, aria] = LABELS[state];
    pStatus.textContent = label;
    pHint.textContent = hint;
    power.setAttribute('aria-label', aria);
    if (state !== 'on' || !wasOn) runTimer(state !== 'off');

    if (on) {
      stat('svc').textContent = 'Работают';
      countTo(stat('ping'), 11, 'мс');
      countTo(stat('down'), 313.9, 'Мб/с');
      stat('up').textContent = '161.0 Мб/с';
    } else if (state === 'off') {
      ['vpn', 'zapret', 'tg'].forEach((k) => dot(k).classList.remove('on'));
      stat('svc').textContent = 'Выключены';
      stat('ping').innerHTML = '- <i>мс</i>';
      stat('down').innerHTML = '- <i>Мб/с</i>';
      stat('up').textContent = '- Мб/с';
      if (video.getAttribute('src')) { video.pause(); video.removeAttribute('src'); video.load(); }
    }
    syncVideo();
  }

  let run = 0;
  const sleep = (ms) => new Promise((r) => setTimeout(r, reduced ? Math.min(ms, 120) : ms));

  async function connect() {
    const id = ++run;
    setState('connecting');
    const seq = [
      [450, 'Запускаю обход', '', 'Запускаю обход: Zapret 2, стратегия SIMPLE FAKE'],
      [650, 'Запускаю Zapret', '', 'Запускаю Zapret'],
      [800, 'Zapret запущен', 'ok', 'Zapret запущен', 'zapret'],
      [450, 'Запускаю TgWsProxy', '', 'Запускаю TgWsProxy'],
      [700, 'TgWsProxy запущен', 'ok', 'TgWsProxy запущен', 'tg'],
    ];
    for (const [ms, s, type, l, d] of seq) {
      await sleep(ms);
      if (id !== run) return;
      step(s, type);
      log(l, type);
      if (d) dot(d).classList.add('on');
    }
    dot('vpn').classList.add('on');
    await sleep(250);
    if (id !== run) return;
    setState('on');
    log('Готово: Discord, YouTube и Telegram должны работать', 'ok');
    setTimeout(() => { if (on) yt.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'center' }); }, 450);
  }

  async function disconnect(cancelled) {
    const id = ++run;
    setState('off');
    if (cancelled) {
      step('Запуск отменён', 'off');
      log('Запуск отменён', 'off');
      return;
    }
    for (const [s, type] of [['Выключаю Zapret', ''], ['Zapret выключен', 'off'], ['Выключаю TgWsProxy', ''], ['TgWsProxy выключен', 'off']]) {
      if (id !== run) return;
      step(s, type);
      log(s, type);
      await sleep(160);
    }
  }

  power.addEventListener('click', () => {
    const st = win.dataset.state;
    if (st === 'off') connect();
    else disconnect(st === 'connecting');
  });

  logBtn.addEventListener('click', () => {
    const open = !win.classList.contains('is-log');
    win.classList.toggle('is-log', open);
    logBtn.setAttribute('aria-expanded', String(open));
    more.textContent = open ? 'Свернуть' : 'Развернуть';
    if (open) view.scrollTop = view.scrollHeight;
  });

  document.addEventListener('visibilitychange', syncVideo);
  setState('off');
  log('NetFix запущен', 'hd');
  log('Установлен Zapret 2, стратегия SIMPLE FAKE');
  log('Новые обходы и гайды: <a href="https://t.me/NetFixRuBi" target="_blank" rel="noopener">t.me/NetFixRuBi</a>');
  log('Обход выключен. Нажмите «Включить»');
})();
