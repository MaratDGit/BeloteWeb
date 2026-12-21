import { useEffect, useRef, useState } from 'react'
import type { HintView, LegalAction } from './api'
import { actionIdLabel, factText, hintDetail } from './cards'
import { hintRemark } from './hintRemark'
import { SunFace } from './LiveBot'
import './liveBot.css' // the smiley's face and bubble
import type { Mood } from './liveCommentary'

/** How long a hint keeps the talking face when it is not said aloud (by its length). */
const readTime = (text: string) => Math.min(3200, Math.max(1100, text.length * 36))

/** A Russian voice of the browser, a man's when there is one (the same choice as the bottom bot on the air). */
function pickVoice(): SpeechSynthesisVoice | null {
  const ru = typeof speechSynthesis === 'undefined' ? [] : speechSynthesis.getVoices().filter((v) => v.lang.toLowerCase().startsWith('ru'))
  return ru.find((v) => /pavel|dmitr|male|муж|юрий|yuri/i.test(v.name) && !/female/i.test(v.name)) ?? ru[0] ?? null
}

/**
 * The strong bot's hints in a game «с подсказками», said by the yellow smiley of the air (LiveBot.tsx): the advice in its bubble
 * (the line of hintRemark.ts, as the agent's desktop bot says it), aloud with a voice of the browser when 🔊 is on (only the
 * advice itself: «Дама пик.»), «Почему?» opens the whole reason. A new position cuts the old hint short. While the person's
 * desktop bot runs (`desktopBot`), that bot says the hints and this one only says so.
 */
export function HintBot({ game, hint, action, myTurn, desktopBot, onHide }: {
  game: string
  hint?: HintView
  action?: LegalAction
  myTurn: boolean
  desktopBot: boolean
  onHide: () => void
}) {
  const [voice, setVoice] = useState(() => localStorage.getItem('belote.hints.voice') === '1')
  const [talking, setTalking] = useState(false)
  const [open, setOpen] = useState(false)
  const voiceRef = useRef<SpeechSynthesisVoice | null>(null)
  const said = useRef<string | null>(null)
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined)

  const line = hint ? hintRemark({ playing: true, game, hint, action }) : null
  const forced = hint?.explanation?.kind === 'forced'

  useEffect(() => {
    if (typeof speechSynthesis === 'undefined') return
    const on = () => (voiceRef.current = pickVoice())
    on()
    speechSynthesis.addEventListener('voiceschanged', on)
    return () => speechSynthesis.removeEventListener('voiceschanged', on)
  }, [])

  // a new hint: said once (a new position cuts the previous one short)
  useEffect(() => {
    if (desktopBot || !line || said.current === line.key) return
    said.current = line.key
    setOpen(false)
    clearTimeout(timer.current)
    setTalking(true)
    const stop = () => setTalking(false)
    if (voice && typeof speechSynthesis !== 'undefined') {
      speechSynthesis.cancel()
      const u = new SpeechSynthesisUtterance(line.speech)
      if (voiceRef.current) u.voice = voiceRef.current
      u.lang = voiceRef.current?.lang ?? 'ru-RU'
      u.rate = 1.3
      u.pitch = 0.95
      u.onend = stop
      u.onerror = stop
      speechSynthesis.speak(u)
      // the browser may not speak (no click on the page yet) or never report the end
      timer.current = setTimeout(stop, (line.speech.length * 110) / u.rate + 2500)
    } else {
      timer.current = setTimeout(stop, readTime(line.text))
    }
  }, [line, voice, desktopBot])

  // leaving the game stops the voice
  useEffect(
    () => () => {
      clearTimeout(timer.current)
      if (typeof speechSynthesis !== 'undefined') speechSynthesis.cancel()
    },
    [],
  )

  const toggleVoice = () => {
    localStorage.setItem('belote.hints.voice', voice ? '0' : '1')
    if (voice && typeof speechSynthesis !== 'undefined') speechSynthesis.cancel()
    setVoice(!voice)
  }

  if (desktopBot)
    return (
      <div className="hint-bot quiet-bot">
        🙂 Подсказывает бот на компьютере
        <button type="button" className="ghost small" onClick={onHide} title="Не показывать подсказки">
          ✕
        </button>
      </div>
    )

  const text = !myTurn
    ? 'Жду вашего хода — тогда подскажу.'
    : !hint
      ? 'Думаю над вашим ходом…'
      : forced
        ? `Ход один: ${actionIdLabel(hint.actionId)}.`
        : (line?.text ?? '')
  const mood: Mood = !myTurn ? 'idle' : !hint ? 'thinking' : talking ? 'talk' : 'happy'
  const e = hint?.explanation
  const detail = myTurn && e && (e.kind === 'bid' || e.kind === 'play')
  return (
    <div className={`hint-bot live-bot live-bot-bottom${talking ? ' speaking' : ''}${!myTurn ? ' sleepy' : ''}`}>
      <div className="live-bot-who">
        <SunFace mood={mood} talking={talking} key={line?.key} />
        <span>Подсказчик</span>
      </div>
      <div className="hint-bot-talk">
        <div className="live-bot-bubble" key={line?.key ?? text}>
          {text}
          {detail && (
            <button type="button" className="hint-why" onClick={() => setOpen(!open)}>
              {open ? 'Скрыть' : 'Почему?'}
            </button>
          )}
        </div>
        {detail && open && (
          <div className="hint-more">
            <p>{hintDetail(e)}</p>
            {(e.options?.length ?? 0) > 1 && (
              <table className="rv-options">
                <tbody>
                  {[...(e.options ?? [])]
                    .sort((a, b) => b.value - a.value)
                    .slice(0, 5)
                    .map((o) => (
                      <tr key={o.actionId} className={o.chosen ? 'chosen' : ''}>
                        <td>
                          {actionIdLabel(o.actionId)} {o.chosen && '✓'}
                        </td>
                        <td>{(o.value >= 0 ? '+' : '−') + Math.abs(o.value).toFixed(2)}</td>
                      </tr>
                    ))}
                </tbody>
              </table>
            )}
            {e.facts && e.facts.length > 0 && (
              <div className="hint-facts">
                <b>Что известно о картах соперника:</b> {e.facts.map(factText).join('; ')}
              </div>
            )}
          </div>
        )}
      </div>
      <div className="hint-bot-tools">
        <button type="button" className={`live-bot-voice${voice ? ' on' : ''}`} title={voice ? 'Выключить голос' : 'Говорить вслух (голос браузера)'} onClick={toggleVoice}>
          {voice ? '🔊' : '🔈'}
        </button>
        <button type="button" className="live-bot-voice" title="Не показывать подсказки" onClick={onHide}>
          ✕
        </button>
      </div>
    </div>
  )
}
