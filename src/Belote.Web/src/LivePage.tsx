import { useCallback, useEffect, useRef, useState } from 'react'
import { PlayingCard } from './PlayingCard'
import { LiveBots } from './LiveBot'
import { HallTable } from './HallTable'
import { GameRatingPanel, LevelMark } from './GameRatingPanel'
import { OpponentCard, OpponentId } from './OpponentCard'
import './liveBot.css' // the bots' faces
import { api, type GameRating, type LiveFrame, type LiveGameIssues, type LiveHand, type LiveHands, type LiveInfo, type LiveRecording, type LiveRecordingData, type LiveScoreSide, type LiveSide, type LiveSnapshot, type OpponentProfile, type RatedMistake, type WatchedPlayers } from './api'
import { HandsSkeleton, ListSkeleton, MirrorSkeleton, Loading, Sk, SkLines } from './Skeleton'

const RANKS = ['9', '10', 'J', 'Q', 'K', 'A']
const SUITS: [string, string][] = [['C', '♣'], ['D', '♦'], ['H', '♥'], ['S', '♠']]
const prettyCode = (c: string) => c.slice(0, -1) + (SUITS.find(([k]) => k === c.slice(-1))?.[1] ?? '')
const isRed = (c: string) => c.endsWith('D') || c.endsWith('H')

type Tab = 'live' | 'hall' | 'games' | 'issues'

/** The tabs of the list in «Партии»; the first one is the default. */
type GamesTab = 'mine' | 'all'
const GAMES_TABS: { id: GamesTab; name: string; title: string; has: (r: LiveRecording) => boolean }[] = [
  { id: 'mine', name: 'Мои', title: 'Партии, которые играли вы', has: (r) => r.own },
  { id: 'all', name: 'Все', title: 'Все записи, и просмотренные столы тоже', has: () => true },
]

type Score = { bottom: LiveScoreSide; top: LiveScoreSide }

/** The match score from the score bar on the left of the table (agent 0.3.2+ sends it; older frames are read from the texts). */
function readScore(snap: LiveSnapshot): Score | undefined {
  if (snap.score?.bottom && snap.score.top) return { bottom: snap.score.bottom, top: snap.score.top }
  const side = (cls: string): LiveScoreSide | null => {
    const t = snap.texts.find((x) => x.cls.split('.').includes(cls) && /^\d+$/.test(x.s))
    if (!t) return null
    const near = snap.texts
      .filter((x) => x !== t && !/^\d+$/.test(x.s) && !x.cls && Math.abs(x.y - t.y) <= 60 && Math.abs(x.x + x.w / 2 - (t.x + t.w / 2)) <= 40)
      .sort((a, b) => Math.abs(a.y - t.y) - Math.abs(b.y - t.y))[0]
    return { n: Number(t.s), name: near?.s ?? null }
  }
  const bottom = side('scoreBar_player-score')
  const top = side('scoreBar_opponent-score')
  return bottom && top ? { bottom, top } : undefined
}

/** The players of a watched game: the one below first, as on the table (P1 : P2). */
function Players({ p }: { p: WatchedPlayers }) {
  return (
    <>
      Играют: <b className="live-opponent" title="Внизу стола (P1)">{p.bottom}</b> — <b className="live-opponent" title="Вверху стола (P2)">{p.top}</b>
    </>
  )
}

/** Every change of the score bar = one finished hand: the points of the hand are the differences. */
function scoreRows(frames: { t: string; snapshot: LiveSnapshot }[]) {
  const rows: { at: string; bottom: number; top: number; db: number; dt: number; bn: string | null; tn: string | null }[] = []
  let prev: Score | undefined
  for (const f of frames) {
    const s = readScore(f.snapshot)
    if (!s) continue
    if (!prev || s.bottom.n !== prev.bottom.n || s.top.n !== prev.top.n) {
      rows.push({ at: f.t, bottom: s.bottom.n, top: s.top.n, db: prev ? s.bottom.n - prev.bottom.n : 0, dt: prev ? s.top.n - prev.top.n : 0, bn: s.bottom.name, tn: s.top.name })
      prev = s
    }
  }
  return rows
}

function ScoreTable({ frames }: { frames: { t: string; snapshot: LiveSnapshot }[] }) {
  const rows = scoreRows(frames)
  if (rows.length === 0) return null
  const last = rows[rows.length - 1]
  return (
    <div className="stack">
      <div className="muted small">
        Счёт на табло слева: <b>{last.bn ?? 'низ'}</b> {last.bottom} : {last.top} <b>{last.tn ?? 'верх'}</b>
      </div>
      {rows.length > 1 ? (
        <table className="games-table">
          <thead>
            <tr>
              <th>Раздача</th>
              <th>{last.bn ?? 'Низ'}</th>
              <th>{last.tn ?? 'Верх'}</th>
              <th>Очки раздачи</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r, i) => (
              <tr key={i}>
                <td>{i === 0 ? 'начало' : i}</td>
                <td>{r.bottom}</td>
                <td>{r.top}</td>
                <td>{i === 0 ? '—' : `${r.db >= 0 ? '+' : ''}${r.db} / ${r.dt >= 0 ? '+' : ''}${r.dt}`}</td>
              </tr>
            ))}
          </tbody>
        </table>
      ) : (
        <div className="muted small">В этой записи счёт на табло не менялся (так показывает просмотр истории: итоговый счёт партии), по раздачам его не разделить.</div>
      )}
    </div>
  )
}

/**
 * «Прямой эфир» has tabs. «Столы тото»: the other site's table of created games (HallTable). «Прямой эфир» (the default): the table of the game on the air now, read by the desktop agent in its
 * Chrome and drawn at the same places. «Партии»: the saved games, the list on the left and the selected game replayed on the right.
 * Cards the site has not been told the name of yet are marked: the admin clicks one and says which card it is (once per card).
 */
/** Asked before the person leaves the page: true = held back (the page asks and calls `leave` if they go on). */
export type LeaveGuard = (leave: () => void) => boolean

export function LivePage({ isAdmin, meId, setLeaveGuard }: { isAdmin: boolean; meId: string; setLeaveGuard: (g: LeaveGuard | null) => void }) {
  const [tab, setTab] = useState<Tab>('live')
  const [loadedSessions, setSessions] = useState<LiveInfo[]>() // undefined = still loading (the next two as well)
  const sessions = loadedSessions ?? []
  const [loadedRecordings, setRecordings] = useState<LiveRecording[]>()
  const recordings = loadedRecordings ?? []
  const [liveId, setLiveId] = useState<string>()
  const [game, setGame] = useState<string>()
  const [at, setAt] = useState<string>() // a moment of the recording to open (from the journal)
  const [issues, setIssues] = useState<LiveGameIssues[]>()
  const [gamesTab, setGamesTab] = useState<GamesTab>('mine')
  const [labels, setLabels] = useState<Record<string, string>>({})
  const [pick, setPick] = useState<string>() // fingerprint being named
  const [error, setError] = useState<string>()
  const [leaving, setLeaving] = useState<() => void>() // the person wants to leave while their game is being recorded
  const [busy, setBusy] = useState(false)

  // The person's own game on the air that is not saved yet: leaving the page asks what to do with it.
  const mine = sessions.find((s) => s.id === meId && s.recordingState === 'live')
  const onAir = !!mine
  useEffect(() => {
    if (!onAir) {
      setLeaveGuard(null)
      return
    }
    setLeaveGuard((leave) => {
      setLeaving(() => leave)
      return true
    })
    // closing the tab or reloading: the browser shows its own question (it allows no choice of ours)
    const onUnload = (e: BeforeUnloadEvent) => {
      e.preventDefault()
      e.returnValue = ''
    }
    window.addEventListener('beforeunload', onUnload)
    return () => {
      setLeaveGuard(null)
      window.removeEventListener('beforeunload', onUnload)
    }
  }, [onAir, setLeaveGuard])

  /** Delete a game from «Партии» with the unrecognised items filed for it. */
  async function removeGame(r: LiveRecording) {
    if (!window.confirm(`Удалить партию ${r.game}? Вместе с ней уйдут её нераспознанные пункты. Запись переносится в папку discarded на сервере.`)) return
    setBusy(true)
    setError(undefined)
    try {
      await api.liveDeleteRecording(r.game)
      setRecordings((l) => l?.filter((x) => x.game !== r.game))
      setIssues((l) => l?.filter((g) => g.game !== r.game))
      setGame((g) => (g === r.game ? undefined : g))
    } catch (e) {
      setError(String((e as Error).message ?? e))
    } finally {
      setBusy(false)
    }
  }

  /** Finish a game on the air (save = to «Партии»); the list shows the new state at once. */
  async function finish(id: string, save: boolean) {
    setBusy(true)
    try {
      const info = await api.liveFinish(id, save)
      setSessions((l) => l?.map((s) => (s.id === id ? { ...s, recordingState: info.recordingState, recording: info.recording } : s)))
      api.liveRecordings().then(setRecordings).catch(() => {})
      return true
    } catch (e) {
      setError(String((e as Error).message ?? e))
      return false
    } finally {
      setBusy(false)
    }
  }

  // who is on the air, and the saved games
  useEffect(() => {
    let stop = false
    const tick = () => {
      api
        .liveList()
        .then((l) => {
          if (stop) return
          setSessions(l)
          setLiveId((cur) => (cur && l.some((s) => s.id === cur) ? cur : (l.find((s) => s.live) ?? l[0])?.id))
        })
        .catch((e) => setError(String(e.message ?? e)))
      api.liveRecordings().then((r) => !stop && setRecordings(r)).catch(() => {})
      api.liveIssues().then((r) => !stop && setIssues(r)).catch(() => {})
    }
    tick()
    const t = setInterval(tick, 3000)
    return () => {
      stop = true
      clearInterval(t)
    }
  }, [])

  async function name(code: string | null) {
    if (!pick) return
    try {
      await api.liveLabel(pick, code)
      setLabels((l) => {
        const n = { ...l }
        if (code) n[pick] = code
        else delete n[pick]
        return n
      })
    } catch (e) {
      setError(String((e as Error).message ?? e))
    }
    setPick(undefined)
  }

  const onPick = isAdmin ? setPick : undefined
  // the opponents' cards: again whenever a game of the person was saved, deleted, rated or got its opponent
  const [profiles, setProfiles] = useState<Map<string, OpponentProfile>>(new Map())
  const [card, setCard] = useState<string>() // the opponent whose card is open
  const ownGames = recordings.filter((r) => r.own).map((r) => `${r.game}:${r.opponent ?? ''}:${r.frames}:${r.rating?.hands ?? '-'}:${r.rating?.top?.loss ?? ''}`).join()
  useEffect(() => {
    let stop = false
    api.liveOpponents().then((l) => !stop && setProfiles(new Map(l.map((p) => [p.id, p])))).catch(() => {})
    return () => {
      stop = true
    }
  }, [ownGames])
  const closeCard = useCallback(() => setCard(undefined), [])
  const profileOf = (id?: string | null) => (id ? profiles.get(id.split('/')[0].trim()) : undefined)
  const cardOf = card ? profiles.get(card) : undefined
  const opened = recordings.find((r) => r.game === game)
  const onView = sessions.find((s) => s.id === liveId)
  const shownGames = recordings.filter(GAMES_TABS.find((g) => g.id === gamesTab)!.has)

  return (
    <div className={`stack live-page${tab === 'games' ? ' live-full' : tab === 'hall' ? ' live-hall' : ''}`}>
      <div className="bot-choice">
        <button type="button" className={`chip ${tab === 'live' ? 'on' : ''}`} onClick={() => setTab('live')}>
          Прямой эфир{sessions.some((s) => s.live) ? ' ●' : ''}
        </button>
        <button type="button" className={`chip ${tab === 'hall' ? 'on' : ''}`} onClick={() => setTab('hall')}>
          Столы тото
        </button>
        <button type="button" className={`chip ${tab === 'games' ? 'on' : ''}`} onClick={() => setTab('games')}>
          Партии{loadedRecordings && ` (${recordings.length})`}
        </button>
        <button type="button" className={`chip ${tab === 'issues' ? 'on' : ''}`} onClick={() => setTab('issues')}>
          Нераспознанное{issues && ` (${issues.reduce((n, g) => n + g.issues.length, 0)})`}
        </button>
      </div>
      {error && (
        <div className="form-error" onClick={() => setError(undefined)}>
          {error}
        </div>
      )}

      {tab === 'live' && (
        <section className="panel">
          {!loadedSessions ? (
            !error && <LiveSkeleton />
          ) : sessions.length === 0 ? (
            <div className="muted">Пока никто не в эфире. Запустите агента, откройте в его Chrome Totogaming и сядьте за стол (или смотрите игру).</div>
          ) : (
            <div className="stack">
              {sessions.length > 1 && (
                <div className="bot-choice">
                  {sessions.map((s) => (
                    <button key={s.id} type="button" className={`chip ${liveId === s.id ? 'on' : ''}`} onClick={() => setLiveId(s.id)}>
                      {s.user} {s.live ? '● в эфире' : '○ не в эфире'}
                    </button>
                  ))}
                </div>
              )}
              {onView?.opponent && (
                <div>
                  Соперник: <OpponentId id={onView.opponent} p={profileOf(onView.opponent)} onOpen={setCard} />
                </div>
              )}
              {onView?.players && (
                <div>
                  <Players p={onView.players} />
                </div>
              )}
              {liveId && (
                <LiveView
                  key={liveId}
                  id={liveId}
                  labels={labels}
                  setLabels={setLabels}
                  onPick={onPick}
                  isAdmin={isAdmin}
                  busy={busy}
                  onFinish={(save) => finish(liveId, save)}
                />
              )}
            </div>
          )}
        </section>
      )}

      {tab === 'hall' && <HallTable opponents={profiles} onOpponent={setCard} />}
      {cardOf && (
        <OpponentCard
          p={cardOf}
          onClose={closeCard}
          onGame={(g) => {
            closeCard()
            setTab('games')
            setGamesTab('mine')
            setGame(g)
            setAt(undefined)
          }}
        />
      )}

      {tab === 'games' && (
        <div className="live-layout">
          <section className="panel live-list">
            <h3>Партии</h3>
            <div className="row" style={{ gap: 6, flexWrap: 'wrap' }}>
              {GAMES_TABS.map((g) => (
                <button key={g.id} type="button" className={`chip ${gamesTab === g.id ? 'on' : ''}`} title={g.title} onClick={() => setGamesTab(g.id)}>
                  {g.name}
                  {loadedRecordings && ` (${recordings.filter(g.has).length})`}
                </button>
              ))}
            </div>
            {!loadedRecordings && <ListSkeleton n={6} lines={3} />}
            {loadedRecordings?.length === 0 && <div className="muted small">Записей пока нет: партия сохраняется, пока агент видит стол.</div>}
            {recordings.length > 0 && shownGames.length === 0 && <div className="muted small">Здесь пока нет партий.</div>}
            {shownGames.map((r) => (
              <div key={r.game} className="live-row">
                <button
                  type="button"
                  className={`live-item ${game === r.game ? 'on' : ''}`}
                  onClick={() => {
                    setGame(r.game)
                    setAt(undefined)
                  }}
                >
                  <b>
                    {r.game}
                    {r.complete && <span className="live-complete" title="С первой раздачи до конца матча"> полная</span>}
                  </b>
                  {r.opponent && (
                    <span className="small">
                      Соперник: <b className="live-opponent">{r.opponent}</b>
                      <LevelMark level={r.rating?.top?.level} />
                    </span>
                  )}
                  {r.players && (
                    <span className="small">
                      <Players p={r.players} />
                    </span>
                  )}
                  <span className="muted small">
                    {new Date(r.first).toLocaleString('ru-RU', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })}
                  </span>
                </button>
                <button type="button" className="live-del" title="Удалить партию и её нераспознанные пункты" aria-label="Удалить партию" disabled={busy} onClick={() => removeGame(r)}>
                  ✕
                </button>
              </div>
            ))}
          </section>
          {game ? (
            <Replay
              key={game}
              game={game}
              opponent={opened?.opponent}
              profile={opened?.own ? profileOf(opened.opponent) : undefined}
              onOpponent={setCard}
              players={opened?.players}
              own={opened?.own}
              rating={opened?.rating}
              at={at}
              labels={labels} onPick={onPick} isAdmin={isAdmin} />
          ) : (
            <section className="panel live-empty">
              <div className="muted">Выберите партию слева.</div>
            </section>
          )}
        </div>
      )}

      {tab === 'issues' && (
        <IssuesView
          issues={issues}
          setIssues={setIssues}
          isAdmin={isAdmin}
          labels={labels}
          onPick={onPick}
          onOpen={(g, t) => {
            setGame(g)
            setAt(t)
            if (!shownGames.some((r) => r.game === g)) setGamesTab('all') // the opened game must be in the list
            setTab('games')
          }}
          onError={setError}
        />
      )}

      {leaving && mine && (
        <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && setLeaving(undefined)}>
          <div className="modal" role="dialog" aria-label="Партия в эфире">
            <div className="modal-head">
              <h2>Партия ещё в эфире</h2>
              <button className="ghost" onClick={() => setLeaving(undefined)} aria-label="Остаться">
                ✕
              </button>
            </div>
            <div className="modal-body stack">
              <p>Партия {mine.recording} записывается и ещё не сохранена. Сохранить её в «Партии» перед уходом со страницы?</p>
              <p className="muted small">
                «Не сохранять» убирает запись этой партии из списка, и дальше она не записывается. Если просто остаться, запись продолжится и
                сохранится сама, когда агент уйдёт со стола или начнётся другая партия.
              </p>
              <div className="inline-form">
                <button
                  className="primary small"
                  disabled={busy}
                  onClick={async () => {
                    const go = leaving
                    if (await finish(mine.id, true)) {
                      setLeaving(undefined)
                      go()
                    }
                  }}
                >
                  Сохранить и уйти
                </button>
                <button
                  className="secondary small"
                  disabled={busy}
                  onClick={async () => {
                    const go = leaving
                    if (await finish(mine.id, false)) {
                      setLeaving(undefined)
                      go()
                    }
                  }}
                >
                  Не сохранять
                </button>
                <button className="ghost small" onClick={() => setLeaving(undefined)}>
                  Остаться
                </button>
              </div>
            </div>
          </div>
        </div>
      )}

      {pick && (
        <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && setPick(undefined)}>
          <div className="modal" role="dialog" aria-label="Какая это карта">
            <div className="modal-head">
              <h2>Какая это карта?</h2>
              <button className="ghost" onClick={() => setPick(undefined)} aria-label="Закрыть">
                ✕
              </button>
            </div>
            <div className="modal-body">
              <img src={`/api/live/sprite/${pick}`} alt="" style={{ height: 150 }} />
              {SUITS.map(([s, sym]) => (
                <div key={s} className="bot-choice">
                  {RANKS.map((r) => (
                    <button key={r} type="button" className="chip" style={{ color: isRed(r + s) ? '#c0392b' : undefined }} onClick={() => name(r + s)}>
                      {r}
                      {sym}
                    </button>
                  ))}
                </div>
              ))}
              {labels[pick] && (
                <button type="button" className="ghost small" onClick={() => name(null)}>
                  убрать подпись ({prettyCode(labels[pick])})
                </button>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  )
}

/** «Прямой эфир» until it is known who is on the air. */
function LiveSkeleton() {
  return (
    <div className="stack">
      <Loading>
        <Sk w="50%" />
      </Loading>
      <MirrorSkeleton />
    </div>
  )
}

/** The table on the air, polled about twice a second. */
function LiveView({
  id,
  labels,
  setLabels,
  onPick,
  isAdmin,
  busy,
  onFinish,
}: {
  id: string
  labels: Record<string, string>
  setLabels: (l: Record<string, string>) => void
  onPick?: (fp: string) => void
  isAdmin: boolean
  busy: boolean
  onFinish: (save: boolean) => Promise<boolean>
}) {
  const [frame, setFrame] = useState<LiveFrame>()
  const [snap, setSnap] = useState<LiveSnapshot>()
  const [error, setError] = useState<string>()
  const rev = useRef<number | undefined>(undefined)
  const [showRec, setShowRec] = useState(() => localStorage.getItem('belote.live.recognition') !== '0')
  const toggleRec = () =>
    setShowRec((v) => {
      localStorage.setItem('belote.live.recognition', v ? '0' : '1')
      return !v
    })

  const [showBot, setShowBot] = useState(() => localStorage.getItem('belote.live.bot') !== '0')
  const toggleBot = () =>
    setShowBot((v) => {
      localStorage.setItem('belote.live.bot', v ? '0' : '1')
      return !v
    })

  useEffect(() => {
    let stop = false
    const tick = async () => {
      try {
        const f = await api.liveGet(id, rev.current)
        if (stop) return
        setFrame(f)
        if (!f.unchanged && f.snapshot) {
          setSnap(f.snapshot)
          if (f.labels) setLabels(f.labels)
          rev.current = f.rev
        }
      } catch (e) {
        if (!stop) setError(String((e as Error).message ?? e))
      }
    }
    tick()
    const t = setInterval(tick, 600)
    return () => {
      stop = true
      clearInterval(t)
    }
  }, [id, setLabels])

  const hands = useLiveHands(frame?.recording ?? undefined, frame?.rev ?? 0)
  const desktopBot = !!frame?.desktopBot
  const table = snap ? <Mirror snap={snap} labels={labels} onPick={onPick} dim={!frame?.live} /> : <MirrorSkeleton />
  const unnamed = new Set(snap?.cards.filter((c) => c.fp && !labels[c.fp]).map((c) => c.fp))
  return (
    <div className="stack">
      <div className="live-air-bar">
        <div className="muted small" style={{ flex: 1 }}>
        {frame?.live ? '● в эфире' : '○ не в эфире'} · карт на столе: {snap?.cards.length ?? 0} · обновлено {frame ? new Date(frame.updated).toLocaleTimeString('ru-RU') : '—'}
        {unnamed.size > 0 && isAdmin ? ` · не подписано карт: ${unnamed.size} (нажмите на карту с пунктирной рамкой)` : ''}
        </div>
        {frame?.recordingState === 'live' && (
          <button
            type="button"
            className="primary small"
            disabled={busy}
            title="Партия попадёт в «Партии». Если игра продолжится, запись дополнится в той же партии."
            onClick={async () => {
              if (await onFinish(true)) setFrame((f) => (f ? { ...f, recordingState: 'saved', savedHow: 'button' } : f))
            }}
          >
            Сохранить партию
          </button>
        )}
        {frame?.recordingState === 'saved' && (
          <span className="muted small">
            ✓ партия {frame.recording} сохранена в «Партиях»
            {frame.savedHow === 'surrender' ? ' (игрок сдался — сохранено автоматически)' : frame.savedHow === 'left' ? ' (агент ушёл со стола — сохранено автоматически)' : ''}
          </span>
        )}
        {desktopBot ? (
          <span className="muted small" title="Пока в Chrome агента работает бот на компьютере, боты на этой странице молчат">
            🙂 комментирует бот на компьютере
          </span>
        ) : (
          <button type="button" className={`chip ${showBot ? 'on' : ''}`} title="Два смайлика-бота, по одному на игрока, рассказывают, что происходит за столом" onClick={toggleBot}>
            {showBot ? 'Скрыть ботов' : 'Боты-комментаторы'}
          </button>
        )}
        <button type="button" className={`chip ${showRec ? 'on' : ''}`} onClick={toggleRec}>
          {showRec ? 'Скрыть распознавание' : 'Показать распознавание'}
        </button>
      </div>
      {error && (
        <div className="form-error" onClick={() => setError(undefined)}>
          {error}
        </div>
      )}
      {snap && readScore(snap) && (
        <div className="muted small">
          Счёт: <b>{readScore(snap)!.bottom.name ?? 'низ'}</b> {readScore(snap)!.bottom.n} : {readScore(snap)!.top.n} <b>{readScore(snap)!.top.name ?? 'верх'}</b>
        </div>
      )}
      <div className={`live-air${showRec ? ' with-rec' : ''}`}>
        <div className="live-air-table">
          {showBot && !desktopBot ? (
            <LiveBots data={hands.data} live={!!frame?.live}>
              {table}
            </LiveBots>
          ) : (
            table
          )}
        </div>
        {showRec && (
          <div className="live-recognized live-air-rec">
            {frame?.recording ? (
              <HandsView key={frame.recording} game={frame.recording} rev={frame.rev} hands={hands} />
            ) : (
              <div className="muted small">Распознавание появится, когда агент пришлёт первый кадр партии.</div>
            )}
          </div>
        )}
      </div>
    </div>
  )
}

/** A saved game replayed frame by frame. */
function Replay({ game, opponent, profile, onOpponent, players, own, rating, at, labels, onPick, isAdmin }: { game: string; opponent?: string | null; profile?: OpponentProfile; onOpponent: (id: string) => void; players?: WatchedPlayers | null; own?: boolean; rating?: GameRating | null; at?: string; labels: Record<string, string>; onPick?: (fp: string) => void; isAdmin: boolean }) {
  const [data, setData] = useState<LiveRecordingData>()
  const [i, setI] = useState(0)
  const [playing, setPlaying] = useState(false)
  const [error, setError] = useState<string>()
  const recognized = useLiveHands(game)
  const [hand, setHand] = useState<{ n: number; click: number }>() // the hand of a mistake that was opened

  useEffect(() => {
    api
      .liveRecording(game)
      .then((d) => {
        setData(d)
        setI(0)
      })
      .catch((e) => setError(String(e.message ?? e)))
  }, [game])

  // opened from the journal: go to that moment
  useEffect(() => {
    if (!data || !at) return
    const when = new Date(at).getTime()
    const k = data.frames.findIndex((f) => new Date(f.t).getTime() >= when)
    if (k >= 0) {
      setPlaying(false)
      setI(k)
    }
  }, [data, at])

  useEffect(() => {
    if (!playing || !data) return
    const t = setInterval(() => {
      setI((x) => {
        if (x + 1 >= data.frames.length) {
          setPlaying(false)
          return x
        }
        return x + 1
      })
    }, 120)
    return () => clearInterval(t)
  }, [playing, data])

  if (error) return <div className="form-error">{error}</div>
  if (!data)
    return (
      <>
        <section className="panel live-game">
          <h3>Игра</h3>
          <Loading>
            <Sk h={30} r={8} />
            <SkLines n={1} />
          </Loading>
          <MirrorSkeleton />
          <Loading>
            <SkLines n={5} h={16} />
          </Loading>
        </section>
        <section className="panel live-recognized">
          <HandsSkeleton />
        </section>
      </>
    )
  const frame = data.frames[i]
  if (!frame) return <div className="muted">В записи нет кадров.</div>
  const all = { ...data.labels, ...labels }
  void isAdmin

  /** The first frame where the card lies on the table (a bid: the start of its hand). */
  const openMistake = (m: RatedMistake) => {
    const h = recognized.data?.hands.find((x) => x.number === m.hand)
    if (!h) return
    const start = Math.max(0, data.frames.findIndex((f) => f.t >= h.start))
    const card = m.trick ? m.action.split(':')[1]?.split('+')[0] : undefined
    const k = card ? data.frames.findIndex((f, n) => n >= start && f.snapshot.cards.some((c) => !c.back && !!c.fp && all[c.fp] === card && c.cls.includes('board_cards'))) : start
    setPlaying(false)
    setI(k >= 0 ? k : start)
    setHand((x) => ({ n: m.hand, click: (x?.click ?? 0) + 1 }))
  }

  return (
    <>
    <section className="panel live-game">
      <h3>Игра</h3>
      <div className="inline-form">
        <button className="secondary small" onClick={() => (i + 1 >= data.frames.length ? (setI(0), setPlaying(true)) : setPlaying((p) => !p))}>
          {playing ? 'Пауза' : i + 1 >= data.frames.length ? 'Сначала' : 'Играть'}
        </button>
        <input
          type="range"
          min={0}
          max={data.frames.length - 1}
          value={i}
          onChange={(e) => {
            setPlaying(false)
            setI(Number(e.target.value))
          }}
          style={{ flex: 1 }}
        />
      </div>
      <div className="muted small">
        партия {game}
        {opponent && (
          <>
            {' '}
            · соперник <OpponentId id={opponent} p={profile} onOpen={onOpponent} />
          </>
        )}
        {players && (
          <>
            {' '}
            · <Players p={players} />
          </>
        )}{' '}
        · кадр {i + 1} / {data.frames.length} · {new Date(frame.t).toLocaleTimeString('ru-RU')}
      </div>
      <Mirror snap={frame.snapshot} labels={all} onPick={onPick} dim={false} />
      <ScoreTable frames={data.frames} />
    </section>
    <section className="panel live-recognized">
      {own && <GameRatingPanel rating={rating} onOpen={openMistake} />}
      <HandsView
        key={hand?.click ?? 0}
        game={game}
        hands={recognized}
        first={hand?.n}
        onJump={(t) => {
          const k = data.frames.findIndex((f) => f.t >= t)
          if (k >= 0) {
            setPlaying(false)
            setI(k)
          }
        }}
      />
    </section>
    </>
  )
}

const ISSUE_KIND: Record<string, string> = {
  Problem: 'не сходится с правилами',
  UnknownText: 'незнакомая надпись',
  UnnamedCard: 'карта без подписи',
  TrumpUnknown: 'козырь не найден',
}

/**
 * The journal of what the recognition could not handle: a summary (the same text / card over all games) and every place by game.
 * Click a place = open the recording at that moment. The server files it at every recognition; a fixed case disappears.
 */
function IssuesView({
  issues: loaded,
  setIssues,
  isAdmin,
  labels,
  onPick,
  onOpen,
  onError,
}: {
  /** undefined = still loading */
  issues?: LiveGameIssues[]
  setIssues: (l: LiveGameIssues[]) => void
  isAdmin: boolean
  labels: Record<string, string>
  onPick?: (fp: string) => void
  onOpen: (game: string, time: string) => void
  onError: (e: string) => void
}) {
  const [busy, setBusy] = useState(false)
  const issues = loaded ?? []
  // the same thing over all games: what to support first
  const summary = new Map<string, { kind: string; key: string; text: string; games: Set<string>; count: number }>()
  for (const g of issues)
    for (const i of g.issues) {
      const id = i.kind + '|' + (i.kind === 'Problem' ? i.text.replace(/^взятка \d+: /, '').replace(/[0-9]+(10)?[CDHS]/g, '…') : i.key)
      const e = summary.get(id) ?? { kind: i.kind, key: i.key, text: i.text, games: new Set<string>(), count: 0 }
      e.games.add(g.game)
      e.count++
      summary.set(id, e)
    }
  const rows = [...summary.values()].filter((e) => !(e.kind === 'UnnamedCard' && labels[e.key])).sort((a, b) => b.count - a.count)
  const time = (t: string) => new Date(t).toLocaleString('ru-RU', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' })

  async function checkAll() {
    setBusy(true)
    try {
      setIssues(await api.liveIssuesCheck())
    } catch (e) {
      onError(String((e as Error).message ?? e))
    }
    setBusy(false)
  }

  return (
    <section className="panel live-issues stack">
      <div className="inline-form">
        <h3 style={{ margin: 0, flex: 1 }}>Что не удалось распознать</h3>
        {isAdmin && (
          <button type="button" className="secondary small" disabled={busy} onClick={checkAll}>
            {busy ? 'Проверяю…' : 'Проверить все записи заново'}
          </button>
        )}
      </div>
      <p className="muted small">
        Сервер записывает сюда каждое место, где распознавание не справилось: незнакомые надписи сайта, карты без подписи, раздачи, которые не
        сходятся с правилами, и раздачи без найденного козыря. Список обновляется при каждом распознавании партии и когда агент уходит со стола;
        то, что распознаватель научился понимать, исчезает само. Нажмите на строку, чтобы открыть это место в записи.
      </p>
      {!loaded && <ListSkeleton n={6} lines={1} />}
      {loaded?.length === 0 && <div className="muted">Пока всё распознано.</div>}
      {rows.length > 0 && (
        <>
          <h4>Сводка</h4>
          <table className="live-issue-table">
            <tbody>
              {rows.map((e) => (
                <tr key={e.kind + e.key + e.text}>
                  <td className="muted small">{ISSUE_KIND[e.kind] ?? e.kind}</td>
                  <td>
                    {e.kind === 'UnnamedCard' ? (
                      <img src={`/api/live/sprite/${e.key}`} alt="" className="live-issue-card" onClick={() => onPick?.(e.key)} style={{ cursor: onPick ? 'pointer' : undefined }} />
                    ) : e.kind === 'UnknownText' ? (
                      <b>«{e.key}»</b>
                    ) : (
                      e.text
                    )}
                  </td>
                  <td className="muted small">
                    {e.count} раз, партий: {e.games.size}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
      {issues.map((g) => (
        <div key={g.game} className="live-issue-game">
          <h4>
            Партия {g.game} <span className="muted small">· {g.user} · раздач {g.hands} · проверено {time(g.checked)}</span>
          </h4>
          {g.issues.map((i, k) => (
            <button key={k} type="button" className="live-issue" onClick={() => onOpen(g.game, i.time)}>
              <span className="muted small">{time(i.time)}</span>
              <span className="muted small">{i.hand ? `раздача ${i.hand}` : 'до раздачи'}</span>
              <span className="small">{ISSUE_KIND[i.kind] ?? i.kind}</span>
              <span>
                {i.kind === 'UnnamedCard' ? (
                  <>
                    <img src={`/api/live/sprite/${i.key}`} alt="" className="live-issue-card" /> {labels[i.key] ? `теперь подписана: ${prettyCode(labels[i.key])}` : ''}
                  </>
                ) : (
                  i.text
                )}
              </span>
            </button>
          ))}
        </div>
      ))}
    </section>
  )
}

const SUIT_NAMES: Record<string, string> = { C: 'трефы', D: 'бубны', H: 'черви', S: 'пики', NT: 'бой (без козыря)' }

/**
 * What the server recognised in the recording: hand by hand, the bids, the trump and every trick (click a hand to see it).
 * With `rev` (the game on the air) it is fetched again as the table changes and follows the newest hand until another is picked.
 */
/**
 * The recognised hands of a recording. With `rev` (the game on the air) fetched again whenever the table changed, at most about once
 * a second; without `game` nothing is fetched.
 */
function useLiveHands(game: string | undefined, rev?: number) {
  const [data, setData] = useState<LiveHands>()
  const [error, setError] = useState<string>()
  const live = rev !== undefined
  const latest = useRef(rev)
  latest.current = rev
  useEffect(() => {
    setData(undefined)
    if (!game) return
    let stop = false
    let fetched: number | undefined
    let busy = false
    const load = () => {
      if (busy || (fetched !== undefined && fetched === latest.current)) return
      busy = true
      const at = latest.current
      api
        .liveHands(game)
        .then((d) => {
          if (stop) return
          setData(d)
          setError(undefined)
          fetched = at
        })
        .catch((e) => !stop && setError(String(e.message ?? e)))
        .finally(() => (busy = false))
    }
    load()
    // on the air: again whenever the table changed, at most about once a second
    const t = live ? setInterval(load, 1000) : undefined
    return () => {
      stop = true
      clearInterval(t)
    }
  }, [game, live])
  return { data, error }
}

/** `first`: the number of the hand to open with. */
function HandsView({ game, onJump, rev, hands, first }: { game: string; onJump?: (t: string) => void; rev?: number; first?: number; hands?: { data?: LiveHands; error?: string } }) {
  const own = useLiveHands(hands ? undefined : game, rev)
  const { data, error } = hands ?? own
  const [picked, setPicked] = useState<number>() // undefined: follow the newest hand
  const live = rev !== undefined
  if (error && !data) return <div className="form-error">{error}</div>
  if (!data) return <HandsSkeleton />
  const ix = picked ?? (live ? data.hands.length - 1 : Math.max(0, data.hands.findIndex((h) => h.number === first)))
  const who = (s: LiveSide | null) => (s == null ? '?' : data.guest ? (s === 'bottom' ? 'P1 (снизу)' : 'P2 (сверху)') : s === 'bottom' ? 'Вы' : 'Соперник')
  return (
    <div className="stack">
      <h3>
        {live ? 'Игра сейчас' : 'Распознанная игра'}: {data.hands.length} раздач, без противоречий {data.consistent}
      </h3>
      <p className="muted small">
        {live
          ? 'Раздачи, торговля и взятки этой партии распознаются по ходу игры. Карты соперника видны, когда он их сыграл. Красным — где распознанное не сходится с правилами.'
          : 'Сервер переводит кадры в раздачи, торговлю и взятки и проверяет каждую раздачу правилами (кто взял взятку, ход в масть). Красным — где распознанное не сходится с правилами. Нажмите на раздачу, чтобы перейти к ней в записи.'}
      </p>
      {data.hands.length > 0 && (
        <nav className="review-hands">
          {data.hands.map((h, i) => (
            <button
              key={h.number}
              type="button"
              className={`rh-tab ${i === Math.min(ix, data.hands.length - 1) ? 'on' : ''}`}
              onClick={() => {
                setPicked(live && i === data.hands.length - 1 ? undefined : i)
                onJump?.(h.start)
              }}
            >
              Раздача {h.number}
              {h.problems.length > 0 && <span style={{ color: '#ff8d95' }}> !</span>}
            </button>
          ))}
        </nav>
      )}
      {data.hands[Math.min(ix, data.hands.length - 1)] && (
        <HandCard h={data.hands[Math.min(ix, data.hands.length - 1)]} who={who} onJump={onJump ?? (() => {})} live={live && ix === data.hands.length - 1} />
      )}
    </div>
  )
}

function HandCard({ h, who, onJump, live }: { h: LiveHand; who: (s: LiveSide | null) => string; onJump: (t: string) => void; live?: boolean }) {
  const bidText = (k: string) => (k === 'pass' ? 'пас' : k === 'take' ? 'беру' : k === 'takewithcard' ? 'беру с картой' : 'беру без карты')
  const flags = [
    h.partial && 'запись началась посреди раздачи',
    h.cut && (live ? 'раздача идёт' : 'запись оборвалась'),
    h.conceded && 'раздача закончена досрочно',
  ].filter(Boolean)
  const trump = h.trumpKnown ? h.trump ?? undefined : undefined
  const isTrump = (c: string) => !!trump && trump !== 'NT' && c.endsWith(trump)
  // Each side's cards: the 9 seen in the hand (a replay: the person's own), else the 9 it played (all tricks seen).
  const played = (side: LiveSide) => h.tricks.map((t) => (t.leader === side ? t.lead : t.answer)).filter((c): c is string => !!c)
  const sortCards = (cards: string[]) => [...cards].sort((a, b) => a.slice(-1).localeCompare(b.slice(-1)) || RANKS.indexOf(a.slice(0, -1)) - RANKS.indexOf(b.slice(0, -1)))
  const handOf = (side: LiveSide) => {
    const seen = side === 'bottom' ? h.bottomCards : h.topCards
    if (seen) return { cards: sortCards(seen), note: side === 'bottom' && h.bottomCards ? '' : ' (по сыгранным картам)' }
    const p = played(side)
    return { cards: sortCards(p), note: p.length === 9 ? ' (по сыгранным картам)' : ` (сыграно ${p.length} из 9)` }
  }
  return (
    <div className={`live-hand${h.problems.length ? ' live-hand-bad' : ''}`} onClick={() => onJump(h.start)}>
      <div className="live-hand-head">
        <b>Раздача {h.number}</b>
        {h.openCard && (
          <span className="rv-tc">
            открыта <PlayingCard code={h.openCard} size="sm" />
          </span>
        )}
        <span>
          козырь: {h.trumpKnown ? <b>{SUIT_NAMES[h.trump ?? 'NT']}</b> : <span className="muted">не ясен ({h.trumpHow})</span>}
        </span>
        {h.taker && <span>заказал: {who(h.taker)}</span>}
        {h.scoreBefore && h.scoreAfter && (h.scoreAfter.bottom !== h.scoreBefore.bottom || h.scoreAfter.top !== h.scoreBefore.top) && (
          <span>
            счёт {h.scoreBefore.bottom}:{h.scoreBefore.top} → {h.scoreAfter.bottom}:{h.scoreAfter.top}
          </span>
        )}
      </div>
      {flags.length > 0 && <div className="muted small">{flags.join(' · ')}</div>}
      {h.bids.length > 0 && <div className="small">Торговля: {h.bids.map((b) => `${who(b.side)} — ${bidText(b.kind)}`).join(', ')}</div>}
      {h.calls.length > 0 && <div className="small">Объявления и реплики: {h.calls.map((c) => `${who(c.side)}: ${c.meaning ?? `«${c.text}»`}`).join(', ')}</div>}
      {(['top', 'bottom'] as LiveSide[]).map((side) => {
        const { cards, note } = handOf(side)
        if (cards.length === 0) return null
        return (
          <div key={side} className="rv-player">
            <div className="rv-name">
              Карты: {who(side)}
              {note}
            </div>
            <div className="rv-hand">
              {cards.map((c) => (
                <PlayingCard key={c} code={c} size="sm" trump={isTrump(c)} />
              ))}
            </div>
          </div>
        )
      })}
      {live && h.cut && h.bottomCards && (
        <div className="rv-player">
          <div className="rv-name">На руке сейчас: {who('bottom')}</div>
          <div className="rv-hand">
            {sortCards(h.bottomCards.filter((c) => !played('bottom').includes(c))).map((c) => (
              <PlayingCard key={c} code={c} size="sm" trump={isTrump(c)} />
            ))}
          </div>
        </div>
      )}
      {h.tricks.length > 0 && (
        <div className="live-tricks">
          {h.tricks.map((t) => (
            <div key={t.number} className="live-trick" title={t.orderSure ? undefined : 'порядок карт в этой взятке угадан'}>
              <div className="muted small">
                {t.number}. ходит {who(t.leader)}
                {t.orderSure ? '' : ' ~'}
              </div>
              <div className="rv-row">
                <PlayingCard code={t.lead} size="sm" trump={isTrump(t.lead)} />
                {t.answer ? <PlayingCard code={t.answer} size="sm" trump={isTrump(t.answer)} /> : <PlayingCard back size="sm" />}
              </div>
              <div className="small">→ {t.winner ? who(t.winner) : '?'}</div>
            </div>
          ))}
        </div>
      )}
      {h.pointsBottom != null && h.pointsTop != null && (
        <div className="small">
          Очки за взятки: {who('bottom')} {h.pointsBottom}, {who('top')} {h.pointsTop}
        </div>
      )}
      {h.problems.map((p) => (
        <div key={p} className="form-error small">
          {p}
        </div>
      ))}
    </div>
  )
}

/** The table drawn where the page of the other site drew it (same proportions, scaled to the width). */
function Mirror({ snap, labels, onPick, dim }: { snap: LiveSnapshot; labels: Record<string, string>; onPick?: (fp: string) => void; dim: boolean }) {
  const box = useRef<HTMLDivElement>(null)
  const [scale, setScale] = useState(0.5)
  useEffect(() => {
    const el = box.current
    if (!el) return
    const on = () => setScale(el.clientWidth / snap.vw)
    on()
    const ro = new ResizeObserver(on)
    ro.observe(el)
    return () => ro.disconnect()
  }, [snap.vw])

  const at = (x: number, y: number, w: number, h: number) => ({ left: x * scale, top: y * scale, width: w * scale, height: h * scale })

  return (
    <div
      ref={box}
      className="live-table"
      style={{ position: 'relative', width: '100%', height: snap.vh * scale, background: '#0d3b30', borderRadius: 8, overflow: 'hidden', opacity: dim ? 0.55 : 1 }}
    >
      {snap.cards.map((c, i) =>
        c.back || !c.fp ? (
          <div key={i} style={{ position: 'absolute', ...at(c.x, c.y, c.w, c.h), background: 'repeating-linear-gradient(45deg,#2a4d8f,#2a4d8f 4px,#1f3a6e 4px,#1f3a6e 8px)', border: '1px solid #fff8', borderRadius: 5 }} />
        ) : (
          <div
            key={i}
            title={labels[c.fp] ? prettyCode(labels[c.fp]) : 'не подписана'}
            onClick={() => onPick?.(c.fp!)}
            style={{ position: 'absolute', ...at(c.x, c.y, c.w, c.h), cursor: onPick ? 'pointer' : undefined, outline: labels[c.fp] ? undefined : '2px dashed #f5c542', borderRadius: 5 }}
          >
            <img src={`/api/live/sprite/${c.fp}`} alt="" style={{ width: '100%', height: '100%', display: 'block' }} />
            {labels[c.fp] && (
              <span style={{ position: 'absolute', right: 2, bottom: 2, background: '#fffe', color: isRed(labels[c.fp]) ? '#c0392b' : '#111', borderRadius: 3, padding: '0 3px', fontSize: Math.max(10, c.h * scale * 0.16), fontWeight: 700 }}>
                {prettyCode(labels[c.fp])}
              </span>
            )}
          </div>
        ),
      )}
      {snap.texts.map((t, i) => (
        <span key={i} style={{ position: 'absolute', ...at(t.x, t.y, t.w, t.h), color: '#fff', fontSize: Math.max(8, t.h * scale * 0.8), lineHeight: 1, whiteSpace: 'nowrap', textShadow: '0 0 3px #000', pointerEvents: 'none' }}>
          {t.s}
        </span>
      ))}
    </div>
  )
}
