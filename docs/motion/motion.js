const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
const film = document.querySelector('.film');
const layoutLink = film.querySelector('.switch');
if (document.documentElement.classList.contains('studio')) {
  layoutLink.href = 'index.html';
  layoutLink.setAttribute('aria-label', '切换到沉浸版');
  layoutLink.lastChild.textContent = '沉浸版';
}

const play = film.querySelector('.play');
const slider = film.querySelector('input');
const clock = film.querySelector('output');
const shot = film.querySelector('.shot');
const question = film.querySelector('.question');
const reply = film.querySelector('.reply');
const phrase = film.querySelector('mark');
const gloss = film.querySelector('.gloss');
const translation = film.querySelector('.subtitles p');
const captions = film.querySelector('.cc');
const expand = film.querySelector('.expand');
const duration = Number(slider.max);
let seconds = reducedMotion.matches ? 6 : 0;
let playing = !reducedMotion.matches;
let visible = false;
let frame;
let lastTick;

function clamp(number) {
  return Math.min(1, Math.max(0, number));
}

// One timeline drives autoplay, manual scrubbing and the paused preview.
function renderFilm() {
  const progress = seconds / duration;
  const highlight = clamp((seconds - 3) / .55);
  const reveal = clamp((seconds - 4.1) / .45);
  const asking = seconds < 1.9;
  if (asking !== reply.hidden) {
    question.hidden = !asking;
    reply.hidden = asking;
    translation.textContent = asking ? '我们要回去吗？' : '都走到这儿了，哪能现在回头。';
  }
  shot.style.transform = reducedMotion.matches ? '' : 'scale(' + (1 + clamp(seconds / 3) * .06) + ')';
  phrase.style.color = highlight ? '' : 'white';
  phrase.style.setProperty('--mask', (1 - highlight) * 100 + '%');
  translation.style.opacity = asking ? 1 : clamp((seconds - 3.35) / .45);
  gloss.style.opacity = reveal;
  gloss.style.visibility = reveal ? 'visible' : 'hidden';
  gloss.style.setProperty('--lift', (1 - reveal) * 16 + 'px');
  clock.value = '0:' + String(Math.floor(seconds)).padStart(2, '0');
  slider.value = seconds;
  slider.style.setProperty('--progress', progress * 100 + '%');
}

function tick(now) {
  seconds = Math.min(duration, seconds + (now - lastTick) / 1000);
  lastTick = now;
  renderFilm();
  if (seconds === duration) {
    playing = false;
    syncPlayback();
  } else {
    frame = requestAnimationFrame(tick);
  }
}

function syncPlayback() {
  cancelAnimationFrame(frame);
  play.classList.toggle('playing', playing);
  play.setAttribute('aria-label', playing ? '暂停演示' : seconds === duration ? '重播演示' : '播放演示');
  if (playing && visible && !document.hidden) {
    lastTick = performance.now();
    frame = requestAnimationFrame(tick);
  }
}

play.addEventListener('click', () => {
  if (seconds === duration) seconds = 0;
  playing = !playing;
  syncPlayback();
});
slider.addEventListener('input', () => {
  playing = false;
  seconds = slider.valueAsNumber;
  renderFilm();
  syncPlayback();
});
captions.addEventListener('click', () => {
  translation.hidden = !translation.hidden;
  captions.setAttribute('aria-pressed', String(!translation.hidden));
});
function toggleFilm() {
  const large = film.classList.toggle('large');
  expand.setAttribute('aria-pressed', String(large));
  expand.setAttribute('aria-label', large ? '缩小演示' : '放大演示');
  for (const element of document.querySelectorAll('header, .pitch, main > section:not(#home), footer')) {
    element.inert = large;
  }
}
expand.addEventListener('click', toggleFilm);
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && film.classList.contains('large')) toggleFilm();
});
new IntersectionObserver(([entry]) => {
  visible = entry.isIntersecting;
  syncPlayback();
}).observe(film);
document.addEventListener('visibilitychange', syncPlayback);
renderFilm();

function select(buttons, selection) {
  for (const button of buttons) {
    const active = button === selection;
    button.setAttribute('aria-pressed', String(active));
    document.getElementById(button.getAttribute('aria-controls')).hidden = !active;
  }
}

const demo = document.getElementById('demo');
const story = demo.querySelector('.story');
const stage = demo.querySelector('.stage');
const dialogue = stage.querySelector('.dialogue');
const steps = Array.from(demo.querySelectorAll('.steps button'));
const historyButtons = demo.querySelectorAll('#follow li button');
const extract = document.getElementById('extract');
const readings = [
  {
    phrase: 'a little further',
    translation: '再往前走一点。',
    meaning: '再远一点。快到山顶了，同行的人用这句话给对方鼓劲。'
  },
  {
    phrase: 'turn back',
    translation: '都走到这儿了，哪能现在回头。',
    meaning: '原路返回。前一句有人提议回去，这里用「回头」劝对方别半途放弃。'
  },
  {
    phrase: 'head back',
    translation: '我们要回去吗？',
    meaning: '动身回去。这里是在征求同伴的意见，看要不要往回走。'
  }
];
let current = -1;

function chooseLine(index) {
  const reading = readings[index];
  const line = historyButtons[index].textContent;
  const [before, after] = line.split(reading.phrase);
  for (const button of historyButtons) button.removeAttribute('aria-current');
  historyButtons[index].setAttribute('aria-current', 'true');
  for (const card of stage.querySelectorAll('article:not(#follow)')) {
    const highlight = document.createElement('b');
    highlight.textContent = reading.phrase;
    card.querySelector('.quote').replaceChildren(before, highlight, after);
    card.querySelector('h4').textContent = reading.phrase;
    card.querySelector('.meaning').textContent = reading.meaning;
    const translation = card.querySelector('.translation');
    if (translation) translation.textContent = reading.translation;
  }
}

function changeStep(index) {
  if (current === index) return;
  current = index;
  select(steps, steps[index]);
  const mode = steps[index].getAttribute('aria-controls');
  stage.dataset.mode = mode;
  dialogue.textContent = mode === 'follow'
    ? document.querySelector('#follow h4').textContent
    : document.querySelector('#read .quote').textContent;
}

// The scroll position and the controls move through the same reversible demo.
function travel() {
  return demo.offsetHeight - story.offsetHeight;
}
function updateStory() {
  const distance = travel();
  if (distance <= 0) {
    stage.style.removeProperty('--zoom');
    return;
  }
  const progress = clamp(-demo.getBoundingClientRect().top / distance);
  stage.style.setProperty('--zoom', 1 + progress * .12);
  changeStep(Math.round(progress * (steps.length - 1)));
}
function goToStep(index) {
  const distance = travel();
  if (distance > 0) {
    const start = scrollY + demo.getBoundingClientRect().top;
    window.scrollTo({ top: start + distance * index / (steps.length - 1), behavior: 'instant' });
  }
  changeStep(index);
}
steps.forEach((button, index) => {
  button.addEventListener('click', () => goToStep(index));
});
function openCard(id) {
  goToStep(steps.findIndex(step => step.getAttribute('aria-controls') === id));
  const next = document.getElementById(id).querySelector('[aria-current], .book, #read .star, .back');
  next.focus({ preventScroll: true });
}
historyButtons.forEach((button, index) => {
  button.addEventListener('click', () => {
    chooseLine(index);
    openCard('read');
  });
});
for (const button of stage.querySelectorAll('[data-step]')) {
  button.addEventListener('click', () => openCard(button.dataset.step));
}
extract.addEventListener('click', () => {
  const enabled = extract.getAttribute('aria-checked') !== 'true';
  extract.setAttribute('aria-checked', String(enabled));
  document.querySelector('#follow small').textContent = enabled ? '正在跟看' : '仅本地识别';
});
window.addEventListener('scroll', updateStory, { passive: true });
window.addEventListener('resize', updateStory);
reducedMotion.addEventListener('change', () => {
  if (reducedMotion.matches) {
    playing = false;
    seconds = 6;
    renderFilm();
    syncPlayback();
  }
  updateStory();
});
chooseLine(Array.from(historyButtons).findIndex(button => button.hasAttribute('aria-current')));
changeStep(0);
updateStory();

const topics = document.querySelectorAll('.sentence button');
for (const topic of topics) {
  topic.addEventListener('click', () => select(topics, topic));
}
