import { useCallback, useEffect, useState } from 'react'
import { api, type AgentInfo, type GameSettings, type Integrations, type Me } from './api'
import { BotTab } from './BotSettings'
import { GameSettingsForm, MOVE_MAX, MOVE_MIN, RESERVE_MAX, clamp } from './GameSettingsForm'
import { FormSkeleton, ListSkeleton, Sk } from './Skeleton'

type Tab = 'game' | 'toto' | 'bot' | 'agent' | 'tunnel' | 'telegram'

/** Popup "Настройки": defaults of a new game, the own ID on Totogaming, the agent (everybody); Cloudflare tunnel and Telegram (admin). */
export function SettingsModal({ me, onClose, onSaved }: { me: Me; onClose: () => void; onSaved: (me: Me) => void }) {
  const [tab, setTab] = useState<Tab>('game')
  const isAdmin = me.role === 'admin'
  const tabs: { id: Tab; label: string }[] = [
    { id: 'game', label: 'Игра' },
    { id: 'toto', label: 'Totogaming' },
    ...(isAdmin ? [{ id: 'bot' as const, label: 'Бот' }] : []),
    { id: 'agent', label: 'Агент' },
    ...(isAdmin ? [{ id: 'tunnel' as const, label: 'Туннель' }, { id: 'telegram' as const, label: 'Telegram' }] : []),
  ]

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose()
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  return (
    <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="modal" role="dialog" aria-modal="true" aria-label="Настройки">
        <div className="modal-head">
          <h2>Настройки</h2>
          <button className="ghost" onClick={onClose} aria-label="Закрыть">
            ✕
          </button>
        </div>
        <div className="settings-layout">
          <div className="tabs" role="tablist" aria-orientation="vertical">
            {tabs.map((t) => (
              <button key={t.id} role="tab" aria-selected={tab === t.id} className={`tab ${tab === t.id ? 'on' : ''}`} onClick={() => setTab(t.id)}>
                {t.label}
              </button>
            ))}
          </div>
          <div className="modal-body" role="tabpanel">
            {tab === 'game' && <GameTab me={me} onSaved={onSaved} />}
            {tab === 'toto' && <TotoTab />}
            {tab === 'bot' && isAdmin && <BotTab />}
            {tab === 'agent' && <AgentTab />}
            {tab === 'tunnel' && isAdmin && <TunnelTab />}
            {tab === 'telegram' && isAdmin && <TelegramTab />}
          </div>
        </div>
      </div>
    </div>
  )
}

function GameTab({ me, onSaved }: { me: Me; onSaved: (me: Me) => void }) {
  const [settings, setSettings] = useState<GameSettings>(me.settings)
  const [bot, setBot] = useState(me.settings.bot)
  const [bots, setBots] = useState<string[]>([])
  const [msg, setMsg] = useState<{ ok: boolean; text: string }>()

  useEffect(() => {
    api.bots().then(setBots).catch(() => {})
  }, [])

  async function save() {
    try {
      const s = await api.saveSettings({
        ...settings,
        moveSeconds: clamp(settings.moveSeconds, MOVE_MIN, MOVE_MAX),
        reserveSeconds: clamp(settings.reserveSeconds, 0, RESERVE_MAX),
        bot,
        expert: me.settings.expert,
      })
      onSaved({ ...me, settings: s })
      setMsg({ ok: true, text: 'Сохранено. Эти значения будут в каждой новой игре.' })
    } catch (e) {
      setMsg({ ok: false, text: String((e as Error).message ?? e) })
    }
  }

  return (
    <div className="stack">
      <p className="muted small">Значения по умолчанию для новой игры. В самой игре их можно поменять только на один раз.</p>
      <GameSettingsForm settings={settings} bot={bot} bots={bots} onChange={(p) => setSettings({ ...settings, ...p })} onBot={setBot} />
      <div className="row-buttons">
        <button className="primary small" onClick={save}>
          Сохранить
        </button>
      </div>
      {msg && <div className={msg.ok ? 'form-ok' : 'form-error'}>{msg.text}</div>}
    </div>
  )
}

/** The person's own ID on Totogaming: with it the opponent is found also when the person joins somebody's table. */
function TotoTab() {
  const [saved, setSaved] = useState<string>()
  const [value, setValue] = useState('')
  const [msg, setMsg] = useState<{ ok: boolean; text: string }>()
  const fail = (e: unknown) => setMsg({ ok: false, text: String((e as Error).message ?? e) })

  useEffect(() => {
    api
      .liveOwnId()
      .then((r) => {
        setSaved(r.id ?? '')
        setValue(r.id ?? '')
      })
      .catch(fail)
  }, [])

  async function save() {
    try {
      const id = (await api.liveSetOwnId(value)).id ?? ''
      setSaved(id)
      setValue(id)
      setMsg({ ok: true, text: id ? 'Сохранено.' : 'ID убран.' })
    } catch (e) {
      fail(e)
    }
  }

  return (
    <form
      className="stack"
      onSubmit={(e) => {
        e.preventDefault()
        void save()
      }}
    >
      <p className="muted small">
        По вашему ID сайт находит вас в таблице столов Totogaming и сохраняет в «Партиях» ID соперника, когда вы садитесь за чужой стол. В таблице к ID
        добавлено «/1», здесь оно не нужно.
      </p>
      <label className="field">
        <span>Мой ID на Totogaming</span>
        {saved === undefined && !msg ? (
          <Sk h={36} r={8} />
        ) : (
          <input value={value} placeholder="например, 100123456" inputMode="numeric" maxLength={20} autoComplete="off" onChange={(e) => setValue(e.target.value)} />
        )}
      </label>
      <div className="row-buttons">
        <button className="primary small" disabled={saved === undefined || value.trim() === saved}>
          Сохранить
        </button>
      </div>
      {msg && <div className={msg.ok ? 'form-ok' : 'form-error'}>{msg.text}</div>}
    </form>
  )
}

function useIntegrations() {
  const [data, setData] = useState<Integrations>()
  const [error, setError] = useState<string>()
  const reload = useCallback(() => api.integrations().then(setData).catch((e) => setError(String(e.message ?? e))), [])
  useEffect(() => {
    reload()
  }, [reload])
  return { data, setData, error, setError, reload }
}

/** The desktop agent: version, download (a zip with this computer's key), what it does. */
function AgentTab() {
  const [info, setInfo] = useState<AgentInfo>()
  const [error, setError] = useState<string>()
  const [loading, setLoading] = useState(false)
  const refresh = useCallback(() => {
    setLoading(true)
    setError(undefined)
    api
      .agentInfo()
      .then(setInfo)
      .catch((e) => setError(String(e.message ?? e)))
      .finally(() => setLoading(false))
  }, [])
  useEffect(() => {
    refresh()
  }, [refresh])

  return (
    <div className="stack">
      <p className="muted small">
        Программа для Windows, живёт в трее. Открывает отдельный Chrome, смотрит ваши партии на других сайтах (пока Totogaming) и
        отправляет их сюда для обучения бота. Обновляется сама; в меню трея (правая кнопка): «Открыть Chrome», версия, «Обновить», «Выход».
        Одна программа на компьютер: скачайте и распакуйте на каждом своём компьютере.
      </p>
      {error && <div className="form-error">{error}</div>}
      {!info && !error && <ListSkeleton n={3} />}
      {info &&
        (info.available ? (
          <>
            <div className="setting">
              <span className="muted">Версия на сайте</span>
              <b>{info.version}</b> <span className="muted small">({((info.sizeBytes ?? 0) / 1048576).toFixed(0)} МБ)</span>
            </div>
            <div>
              <a href="/api/me/agent/download" download="BeloteAgent.zip">
                <button type="button" className="primary">
                  Скачать программу
                </button>
              </a>
            </div>
            <p className="muted small">
              В архиве программа и ключ именно этого скачивания. Не передавайте архив другим. Windows может спросить подтверждение при
              первом запуске: программа пока без подписи. Новое скачивание даёт новый ключ (на пользователя хранится до 10 ключей).
            </p>
            <div className="panel agent-devices">
              <div className="panel-head">
                <h3>Ваши компьютеры на связи</h3>
                <button type="button" className="secondary small" disabled={loading} onClick={refresh} title="Обновить список и переподключиться">
                  {loading ? 'Обновляем…' : '↻ Обновить'}
                </button>
              </div>
              {info.devices.length === 0 ? (
                <span className="muted small">пока никто не отвечал{info.keys ? ` (скачиваний: ${info.keys})` : ''}</span>
              ) : (
                info.devices.map((d) => (
                  <div key={d.machine + d.lastSeen} className="small">
                    <b>{d.machine}</b> · версия {d.version} · {new Date(d.lastSeen).toLocaleString('ru-RU')}
                  </div>
                ))
              )}
            </div>
          </>
        ) : (
          <div className="muted">Программа ещё не опубликована на сервере (администратору: scripts/publish-agent.ps1).</div>
        ))}
    </div>
  )
}

function TunnelTab() {
  const { data, setData, error, setError, reload } = useIntegrations()
  const [minutes, setMinutes] = useState<number>()
  const [busy, setBusy] = useState(false)
  const [copied, setCopied] = useState(false)

  const tunnel = data?.tunnel
  // While it is starting or has a time limit, keep the status fresh.
  useEffect(() => {
    if (tunnel?.state !== 'running' && tunnel?.state !== 'starting') return
    const t = setInterval(reload, 5000)
    return () => clearInterval(t)
  }, [tunnel?.state, reload])

  async function run(f: () => Promise<Integrations>) {
    setBusy(true)
    setError(undefined)
    try {
      setData(await f())
    } catch (e) {
      setError(String((e as Error).message ?? e))
    } finally {
      setBusy(false)
    }
  }

  if (!data) return error ? <div className="form-error">{error}</div> : <FormSkeleton fields={1} />
  const m = minutes ?? data.tunnelMinutes
  const running = tunnel?.state === 'running'
  return (
    <div className="stack">
      <p className="muted small">
        Временный публичный адрес для этого сервера через Cloudflare (cloudflared, «быстрый туннель»). Любой, у кого есть ссылка, увидит страницу входа —
        играть смогут только пользователи, которых вы создали.
      </p>
      <div className={`status-line ${running ? 'on' : ''}`}>
        <i className="dot" />
        {running ? 'Туннель открыт' : tunnel?.state === 'starting' ? 'Открываем туннель…' : tunnel?.state === 'error' ? 'Ошибка' : 'Туннель закрыт'}
      </div>
      {running && tunnel?.url && (
        <div className="link-box">
          <a href={tunnel.url} target="_blank" rel="noreferrer">
            {tunnel.url}
          </a>
          <button
            className="secondary small"
            onClick={() => {
              navigator.clipboard?.writeText(tunnel.url!)
              setCopied(true)
              setTimeout(() => setCopied(false), 1500)
            }}
          >
            {copied ? 'Скопировано' : 'Копировать'}
          </button>
        </div>
      )}
      {running && tunnel?.expiresAt && (
        <div className="muted small">Закроется в {new Date(tunnel.expiresAt).toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit' })}</div>
      )}
      {tunnel?.state === 'error' && tunnel.error && <div className="form-error">{tunnel.error}</div>}
      {!running && (
        <label className="field inline">
          <span>Держать открытым (минут, 0 — пока не остановлю)</span>
          <input type="number" min={0} max={1440} value={m} onChange={(e) => setMinutes(Number(e.target.value))} />
        </label>
      )}
      <div className="row-buttons">
        {!running && (
          <button className="primary" disabled={busy || tunnel?.state === 'starting'} onClick={() => run(() => api.startTunnel(clamp(m, 0, 1440)))}>
            {busy ? 'Открываем…' : 'Открыть туннель'}
          </button>
        )}
        {(running || tunnel?.state === 'starting') && (
          <button className="danger" onClick={() => run(api.stopTunnel)}>
            Остановить туннель
          </button>
        )}
      </div>
      {(running || tunnel?.state === 'starting') && location.hostname.endsWith('.trycloudflare.com') && (
        <div className="muted small">Эта страница открыта через туннель: после остановки она перестанет открываться.</div>
      )}
      {error && <div className="form-error">{error}</div>}
    </div>
  )
}

function TelegramTab() {
  const { data, setData, error } = useIntegrations()
  const [token, setToken] = useState('')
  const [chatId, setChatId] = useState<string>()
  const [keyword, setKeyword] = useState<string>()
  const [notify, setNotify] = useState<boolean>()
  const [minutes, setMinutes] = useState<number>()
  const [msg, setMsg] = useState<{ ok: boolean; text: string }>()

  if (!data) return error ? <div className="form-error">{error}</div> : <FormSkeleton fields={4} />
  const t = data.telegram

  async function save() {
    setMsg(undefined)
    try {
      setData(
        await api.saveTelegram({
          token,
          chatId: chatId ?? t.chatId,
          keyword: keyword ?? t.keyword,
          notify: notify ?? t.notify,
          tunnelMinutes: minutes ?? data!.tunnelMinutes,
        }),
      )
      setToken('')
      setMsg({ ok: true, text: 'Сохранено.' })
    } catch (e) {
      setMsg({ ok: false, text: String((e as Error).message ?? e) })
    }
  }

  return (
    <div className="stack">
      <p className="muted small">
        Создайте бота у @BotFather и вставьте его токен. После каждой партии бот пришлёт короткий итог. Ключевое слово: напишите его боту — откроется
        туннель Cloudflare и бот ответит ссылкой.
      </p>
      <label className="field">
        <span>Токен бота {t.hasToken && <span className="muted small">(сохранён {t.tokenHint}; пусто — не менять)</span>}</span>
        <input type="password" value={token} onChange={(e) => setToken(e.target.value)} placeholder="123456:ABC…" autoComplete="off" />
      </label>
      <label className="field">
        <span>Ключевое слово</span>
        <input value={keyword ?? t.keyword} onChange={(e) => setKeyword(e.target.value)} placeholder="например: открой" maxLength={100} autoComplete="off" />
      </label>
      <label className="field">
        <span>Чат (заполняется само, когда вы впервые напишете боту ключевое слово)</span>
        <input value={chatId ?? t.chatId} onChange={(e) => setChatId(e.target.value)} placeholder="id чата" autoComplete="off" />
      </label>
      <label className="field inline">
        <span>Туннель по слову держать открытым (минут, 0 — без лимита)</span>
        <input type="number" min={0} max={1440} value={minutes ?? data.tunnelMinutes} onChange={(e) => setMinutes(Number(e.target.value))} />
      </label>
      <label className="check">
        <input type="checkbox" checked={notify ?? t.notify} onChange={(e) => setNotify(e.target.checked)} />
        <span>Присылать результат после каждой партии</span>
      </label>
      <div className="row-buttons">
        <button className="primary" onClick={save}>
          Сохранить
        </button>
        <button
          className="secondary"
          disabled={!t.hasToken || !t.chatId}
          onClick={() =>
            api
              .testTelegram()
              .then(() => setMsg({ ok: true, text: 'Сообщение отправлено.' }))
              .catch((e) => setMsg({ ok: false, text: String(e.message ?? e) }))
          }
        >
          Проверить
        </button>
        {t.hasToken && (
          <button
            className="danger"
            onClick={() =>
              api
                .unbindTelegram()
                .then((d) => {
                  setData(d)
                  setChatId(undefined)
                  setMsg({ ok: true, text: 'Бот отвязан.' })
                })
                .catch((e) => setMsg({ ok: false, text: String(e.message ?? e) }))
            }
          >
            Отвязать
          </button>
        )}
      </div>
      {msg && <div className={msg.ok ? 'form-ok' : 'form-error'}>{msg.text}</div>}
    </div>
  )
}
