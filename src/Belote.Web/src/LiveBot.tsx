import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import type { LiveHands, LiveSide } from './api'
import { commentary, type Mood, type Remark } from './liveCommentary'

/** How many lines may wait to be said: when the game runs ahead, older ones are skipped. */
const MAX_QUEUE = 3
/** Pause between two lines, so the bots never talk at once. */
const GAP = 80
/** After this long with nothing new the bots calm down. */
const IDLE_AFTER = 9000

/** How long a line stays when it is not spoken: by its length, shorter when more lines wait. */
const readTime = (r: Remark, behind: number) => Math.min(3200, Math.max(1100, r.text.length * 36)) / (1 + behind * 0.5)

type Pair<T> = { top: T; bottom: T }

/** Each bot's voice: a different browser voice when there are two Russian ones, and a different pitch anyway. */
function pickVoices(): Pair<SpeechSynthesisVoice | null> {
  const all = typeof speechSynthesis === 'undefined' ? [] : speechSynthesis.getVoices()
  const ru = all.filter((v) => v.lang.toLowerCase().startsWith('ru'))
  const male = ru.find((v) => /pavel|dmitr|male|муж|юрий|yuri/i.test(v.name) && !/female/i.test(v.name))
  const female = ru.find((v) => /irina|svetlana|ekaterina|milena|female|жен|алёна|alena|dariya|daria/i.test(v.name))
  const bottom = male ?? ru[0] ?? null
  const top = female && female !== bottom ? female : ru.find((v) => v !== bottom) ?? bottom
  return { top, bottom }
}

/**
 * The two bots of the game on the air: one per player, the top one above the table and the bottom one below (`children` = the
 * table). They tell, as a dialogue, what the server recognised (liveCommentary.ts). Lines are said one at a time: a line is shown
 * when its speech starts and the next one waits until it is over (aloud: the end of the speech; silent: a reading time). When the
 * game runs ahead they speak faster and skip the oldest waiting lines. Voice is off by default.
 */
export function LiveBots({ data, live, children }: { data?: LiveHands; live: boolean; children: ReactNode }) {
  const seen = useRef<Set<string> | null>(null)
  const game = useRef<string | null | undefined>(undefined)
  const queue = useRef<Remark[]>([])
  const busy = useRef(false)
  const token = useRef(0)
  const timers = useRef<{ fallback?: ReturnType<typeof setTimeout>; idle?: ReturnType<typeof setTimeout> }>({})
  const [lines, setLines] = useState<Partial<Pair<Remark>>>({ bottom: HELLO })
  const [speaking, setSpeaking] = useState<LiveSide | null>(null)
  const [moods, setMoods] = useState<Pair<Mood>>({ top: 'idle', bottom: 'talk' })
  const [idle, setIdle] = useState(false)
  const [voice, setVoice] = useState(() => localStorage.getItem('belote.live.botVoice') === '1')
  const voiceRef = useRef(voice)
  voiceRef.current = voice
  const voices = useRef<Pair<SpeechSynthesisVoice | null>>({ top: null, bottom: null })

  useEffect(() => {
    if (typeof speechSynthesis === 'undefined') return
    const on = () => (voices.current = pickVoices())
    on()
    speechSynthesis.addEventListener('voiceschanged', on)
    return () => speechSynthesis.removeEventListener('voiceschanged', on)
  }, [])

  /** Say the next waiting line, if no one is talking. */
  const pump = useCallback(() => {
    if (busy.current) return
    const r = queue.current.shift()
    clearTimeout(timers.current.idle)
    if (!r) {
      setSpeaking(null)
      timers.current.idle = setTimeout(() => {
        setIdle(true)
        setMoods({ top: 'idle', bottom: 'idle' })
      }, IDLE_AFTER)
      return
    }
    busy.current = true
    const my = ++token.current
    const behind = queue.current.length // lines still waiting: speak faster
    setLines((l) => ({ ...l, [r.side]: r }))
    setSpeaking(r.side)
    setIdle(false)
    setMoods((m) => ({ ...m, [r.side]: r.mood, ...(r.other ? { [r.side === 'top' ? 'bottom' : 'top']: r.other } : {}) }))
    const done = () => {
      if (token.current !== my || !busy.current) return
      busy.current = false
      clearTimeout(timers.current.fallback)
      setSpeaking(null)
      setTimeout(pump, GAP)
    }
    if (voiceRef.current && typeof speechSynthesis !== 'undefined') {
      const u = new SpeechSynthesisUtterance(r.speech)
      const v = voices.current[r.side]
      if (v) u.voice = v
      u.lang = v?.lang ?? 'ru-RU'
      const same = voices.current.top === voices.current.bottom
      u.pitch = r.side === 'top' ? (same ? 1.6 : 1.15) : same ? 0.7 : 0.95
      u.rate = Math.min(2.8, (r.rate ?? 1.6) + behind * 0.4)
      // a line not really spoken (speech is allowed only after the person clicked the page, no sound device, no voice) stays
      // for its reading time from when it appeared: the text never runs ahead of what is heard
      const shown = Date.now()
      let started = false
      const notSpoken = () => {
        if (token.current !== my) return
        clearTimeout(timers.current.fallback)
        timers.current.fallback = setTimeout(done, Math.max(0, readTime(r, behind) - (Date.now() - shown)))
      }
      u.onstart = () => (started = true)
      u.onend = () => (started ? done() : notSpoken())
      u.onerror = (e) => (e.error === 'interrupted' || e.error === 'canceled' ? done() : notSpoken())
      speechSynthesis.speak(u)
      // the browser may never report the end: go on after a generous estimate
      timers.current.fallback = setTimeout(done, (r.speech.length * 110) / u.rate + 2500)
    } else {
      timers.current.fallback = setTimeout(done, readTime(r, behind))
    }
  }, [])

  // new lines of the recognised game wait in the queue; the first look at a game only says where it is now
  useEffect(() => {
    if (!data) return
    const all = commentary(data)
    if (seen.current == null || game.current !== data.game) {
      seen.current = new Set(all.map((r) => r.key))
      game.current = data.game
      const last = all[all.length - 1]
      queue.current = [
        { key: `join-${data.game}`, side: 'bottom', text: all.length ? 'Подключились к игре. Вот где мы сейчас.' : 'Подключились к игре. Ждём раздачу.', speech: all.length ? 'Подключились к игре.' : 'Подключились к игре. Ждём раздачу.', mood: 'happy', other: 'happy' },
        ...(last ? [last] : []),
      ]
    } else {
      const fresh = all.filter((r) => !seen.current!.has(r.key))
      if (fresh.length === 0) return
      for (const r of fresh) seen.current.add(r.key)
      queue.current.push(...fresh)
      if (queue.current.length > MAX_QUEUE) queue.current = queue.current.slice(-MAX_QUEUE)
    }
    pump()
  }, [data, pump])

  // (a remount in development goes on with the waiting lines)
  useEffect(() => {
    pump()
    return () => {
      token.current++
      busy.current = false
      clearTimeout(timers.current.fallback)
      clearTimeout(timers.current.idle)
      if (typeof speechSynthesis !== 'undefined') speechSynthesis.cancel()
    }
  }, [pump])

  const toggleVoice = () =>
    setVoice((v) => {
      localStorage.setItem('belote.live.botVoice', v ? '0' : '1')
      if (v && typeof speechSynthesis !== 'undefined') speechSynthesis.cancel() // onend / onerror move to the next line
      return !v
    })

  const guest = !!data?.guest
  const bot = (side: LiveSide) => (
    <LiveBot
      side={side}
      name={guest ? (side === 'bottom' ? 'P1' : 'P2') : side === 'bottom' ? 'Ваш бот' : 'Бот соперника'}
      line={lines[side]}
      mood={!live && speaking !== side ? 'idle' : moods[side]}
      speaking={speaking === side}
      sleepy={idle || !live}
      extra={
        side === 'top' ? (
          <button type="button" className={`live-bot-voice${voice ? ' on' : ''}`} title={voice ? 'Выключить голоса' : 'Говорить вслух (голоса браузера)'} onClick={toggleVoice}>
            {voice ? '🔊' : '🔈'}
          </button>
        ) : undefined
      }
    />
  )
  return (
    <>
      {bot('top')}
      {children}
      {bot('bottom')}
    </>
  )
}

const HELLO: Remark = { key: 'hello', side: 'bottom', text: 'Привет! Мы боты-комментаторы: я за нижнего игрока, а сверху — за верхнего. Ждём игру.', speech: '', mood: 'talk' }

function LiveBot({ side, name, line, mood, speaking, sleepy, extra }: { side: LiveSide; name: string; line?: Remark; mood: Mood; speaking: boolean; sleepy: boolean; extra?: ReactNode }) {
  return (
    <div className={`live-bot live-bot-${side}${speaking ? ' speaking' : ''}${sleepy ? ' sleepy' : ''}`}>
      <div className="live-bot-who">
        {side === 'top' ? <RoboFace mood={mood} talking={speaking} key={line?.key} /> : <SunFace mood={mood} talking={speaking} key={line?.key} />}
        <span>{name}</span>
      </div>
      <div className="live-bot-talk">
        {line ? (
          <div className="live-bot-bubble" key={line.key}>
            {line.text}
          </div>
        ) : (
          <div className="live-bot-bubble quiet">…</div>
        )}
      </div>
      {extra}
    </div>
  )
}

/** The mouth for a mood, centred at (32, 43). */
function Mouth({ mood, talking, color }: { mood: Mood; talking: boolean; color: string }) {
  const line = { fill: 'none', stroke: color, strokeWidth: 2.6, strokeLinecap: 'round' as const }
  if (mood === 'happy') return <path d="M22 40 Q32 51 42 40 Q32 45 22 40 Z" fill={color} className={talking ? 'lb-chat' : undefined} />
  if (mood === 'sad') return <path d="M23 46 Q32 38 41 46" {...line} />
  if (mood === 'surprised') return <ellipse cx="32" cy="43" rx="4.5" ry="5.5" fill={color} className={talking ? 'lb-chat' : undefined} />
  if (mood === 'confused') return <path d="M22 44 Q27 40 32 44 T42 43" {...line} />
  if (mood === 'thinking') return <path d="M26 44 L39 42" {...line} />
  if (mood === 'idle') return <path d="M25 43 Q32 47 39 43" {...line} />
  return <ellipse cx="32" cy="43" rx="7" ry="3.5" fill={color} className={talking ? 'lb-chat' : undefined} />
}

/** Pupils: each bot looks at the table (the top one down, the bottom one up); thinking = up to the side. */
function pupils(mood: Mood, toward: 1 | -1) {
  const dy = mood === 'thinking' ? -2.5 : mood === 'idle' ? 0 : 2 * toward
  const dx = mood === 'thinking' ? 2.5 : 0
  return { transform: `translate(${dx}px, ${dy}px)`, transition: 'transform 0.35s ease' }
}

/** The bottom player's bot: a round yellow smiley with one antenna (the agent's desktop bot draws the same face, DesktopBotWindow.cs). */
export function SunFace({ mood, talking }: { mood: Mood; talking: boolean }) {
  return (
    <div className={`live-bot-face lb-${mood}${talking ? ' talking' : ''}`} aria-hidden>
      <svg viewBox="0 0 64 72" width="60" height="68">
        <defs>
          <radialGradient id="lb-sun" cx="40%" cy="35%" r="70%">
            <stop offset="0%" stopColor="#fff3a8" />
            <stop offset="60%" stopColor="#ffd43b" />
            <stop offset="100%" stopColor="#e8a300" />
          </radialGradient>
        </defs>
        <g transform="translate(0 8)">
          <line x1="32" y1="6" x2="32" y2="-2" stroke="#8a6d00" strokeWidth="2" />
          <circle cx="32" cy="-3" r="3.4" className="lb-bulb" />
          <rect x="2" y="26" width="5" height="11" rx="2" fill="#c98f00" />
          <rect x="57" y="26" width="5" height="11" rx="2" fill="#c98f00" />
          <circle cx="32" cy="32" r="26" fill="url(#lb-sun)" stroke="#b07d00" strokeWidth="1.5" />
          <circle cx="18" cy="39" r="4" fill="#ff8a65" opacity="0.45" />
          <circle cx="46" cy="39" r="4" fill="#ff8a65" opacity="0.45" />
          <g className="lb-eyes">
            <ellipse cx="23" cy="27" rx="5.5" ry={mood === 'surprised' ? 7 : 6} fill="#fff" />
            <ellipse cx="41" cy="27" rx="5.5" ry={mood === 'surprised' ? 7 : 6} fill="#fff" />
            <g style={pupils(mood, -1)}>
              <circle cx="23" cy="27" r="2.8" fill="#222" />
              <circle cx="41" cy="27" r="2.8" fill="#222" />
              <circle cx="24" cy="26" r="0.9" fill="#fff" />
              <circle cx="42" cy="26" r="0.9" fill="#fff" />
            </g>
          </g>
          {mood === 'sad' && <path d="M17 19 L28 21 M47 19 L36 21" stroke="#6b4f00" strokeWidth="1.8" strokeLinecap="round" />}
          {mood === 'confused' && <path d="M17 18 L28 20 M36 17 L47 15" stroke="#6b4f00" strokeWidth="1.8" strokeLinecap="round" />}
          {mood === 'idle' && <path d="M17 26 h12 M35 26 h12" stroke="#b07d00" strokeWidth="5" strokeLinecap="round" />}
          <Mouth mood={mood} talking={talking} color="#6b2b1a" />
        </g>
      </svg>
    </div>
  )
}

/** The top player's bot: a violet square robot with two antennas and a screen face. */
function RoboFace({ mood, talking }: { mood: Mood; talking: boolean }) {
  return (
    <div className={`live-bot-face lb-${mood}${talking ? ' talking' : ''}`} aria-hidden>
      <svg viewBox="0 0 64 72" width="60" height="68">
        <defs>
          <linearGradient id="lb-robo" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stopColor="#b9a6ff" />
            <stop offset="100%" stopColor="#6c4fe0" />
          </linearGradient>
        </defs>
        <g transform="translate(0 8)">
          <line x1="20" y1="8" x2="14" y2="-1" stroke="#4a35a8" strokeWidth="2" />
          <line x1="44" y1="8" x2="50" y2="-1" stroke="#4a35a8" strokeWidth="2" />
          <circle cx="14" cy="-2" r="3" className="lb-bulb" />
          <circle cx="50" cy="-2" r="3" className="lb-bulb lb-bulb2" />
          <rect x="0" y="24" width="6" height="14" rx="2" fill="#4a35a8" />
          <rect x="58" y="24" width="6" height="14" rx="2" fill="#4a35a8" />
          <rect x="5" y="7" width="54" height="50" rx="13" fill="url(#lb-robo)" stroke="#3f2c94" strokeWidth="1.5" />
          <rect x="11" y="15" width="42" height="36" rx="9" fill="#1d1640" />
          <g className="lb-eyes">
            {mood === 'happy' ? (
              <path d="M17 29 Q23 21 29 29 M35 29 Q41 21 47 29" fill="none" stroke="#5dffd2" strokeWidth="3" strokeLinecap="round" />
            ) : mood === 'idle' ? (
              <path d="M17 27 h12 M35 27 h12" stroke="#5dffd2" strokeWidth="3" strokeLinecap="round" />
            ) : (
              <g style={pupils(mood, 1)}>
                <rect x="17" y={mood === 'surprised' ? 20 : 22} width="11" height={mood === 'surprised' ? 12 : 9} rx="3" fill="#5dffd2" />
                <rect x="36" y={mood === 'surprised' ? 20 : 22} width="11" height={mood === 'surprised' ? 12 : 9} rx="3" fill="#5dffd2" />
              </g>
            )}
          </g>
          {mood === 'sad' && <path d="M16 20 L27 22 M48 20 L37 22" stroke="#5dffd2" strokeWidth="1.8" strokeLinecap="round" />}
          {mood === 'confused' && <path d="M16 19 L27 21 M37 18 L48 16" stroke="#5dffd2" strokeWidth="1.8" strokeLinecap="round" />}
          <Mouth mood={mood} talking={talking} color="#5dffd2" />
        </g>
      </svg>
    </div>
  )
}
