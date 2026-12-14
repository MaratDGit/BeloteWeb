import { useCallback, useEffect, useState } from 'react'
import { api, loadTicket, saveTicket, type Me, type SeatTicket } from './api'
import { DashboardPage } from './Dashboard'
import { GameView } from './GameView'
import { HistoryPage } from './HistoryPage'
import { LobbyPage } from './LobbyPage'
import { LoginPage } from './LoginPage'
import { SettingsModal } from './SettingsModal'
import { UsersPage } from './UsersPage'

type Page = 'dashboard' | 'games' | 'history' | 'users'

const MENU: { page: Page; label: string; icon: string }[] = [
  { page: 'dashboard', label: 'Дашборд', icon: '▦' },
  { page: 'games', label: 'Игры', icon: '♠' },
  { page: 'history', label: 'История', icon: '↺' },
]

function parseHash(): { page: Page; arg?: string } {
  const [p, arg] = location.hash.replace(/^#\/?/, '').split('/')
  return { page: (['dashboard', 'games', 'history', 'users'] as const).find((x) => x === p) ?? 'dashboard', arg }
}

export function App() {
  const [me, setMe] = useState<Me | null | undefined>(undefined) // undefined = checking, null = signed out

  useEffect(() => {
    api.me().then(setMe).catch(() => setMe(null))
    const out = () => setMe(null)
    window.addEventListener('belote-unauthorized', out)
    return () => window.removeEventListener('belote-unauthorized', out)
  }, [])

  if (me === undefined) return <div className="boot muted">Загрузка…</div>
  if (me === null) return <LoginPage onLogin={setMe} />
  return <Signed me={me} setMe={setMe} />
}

function Signed({ me, setMe }: { me: Me; setMe: (m: Me | null) => void }) {
  const [ticket, setTicket] = useState<SeatTicket>()
  const [route, setRoute] = useState(parseHash)
  const [drawer, setDrawer] = useState(false)
  const [userMenu, setUserMenu] = useState(false)
  const [settings, setSettings] = useState(false)
  const [error, setError] = useState<string>()
  const isAdmin = me.role === 'admin'

  useEffect(() => {
    const on = () => setRoute(parseHash())
    window.addEventListener('hashchange', on)
    return () => window.removeEventListener('hashchange', on)
  }, [])

  const enter = useCallback((t: SeatTicket) => {
    saveTicket(t)
    history.replaceState(null, '', `/?game=${t.gameId}`)
    setTicket(t)
  }, [])

  // ?game=ID: return to my seat (token saved) or join as the second player.
  useEffect(() => {
    const id = new URLSearchParams(location.search).get('game')
    if (!id) return
    const saved = loadTicket(id)
    if (saved) setTicket(saved)
    else
      api
        .join(id, me.username)
        .then(enter)
        .catch((e) => {
          setError(String(e.message ?? e))
          history.replaceState(null, '', '/')
        })
  }, [me.username, enter])

  if (ticket)
    return (
      <GameView
        ticket={ticket}
        onLeave={() => {
          history.replaceState(null, '', '/#/games')
          setTicket(undefined)
          setRoute(parseHash())
        }}
      />
    )

  const page = route.page === 'users' && !isAdmin ? 'dashboard' : route.page
  const go = (p: string) => {
    location.hash = `#/${p}`
    setDrawer(false)
    setUserMenu(false)
  }
  const title = page === 'users' ? 'Пользователи' : (MENU.find((m) => m.page === page)?.label ?? '')

  async function logout() {
    await api.logout().catch(() => {})
    setMe(null)
  }

  return (
    <div className="shell">
      <div className="topbar-m">
        <button className="ghost burger" onClick={() => setDrawer(true)} aria-label="Меню">
          ☰
        </button>
        <b>{title}</b>
        <span className="logo-s">
          <span className="red">♥</span>♠
        </span>
      </div>
      {drawer && <div className="drawer-backdrop" onClick={() => setDrawer(false)} />}

      <aside className={`sidebar ${drawer ? 'open' : ''}`}>
        <div className="brand">
          <span className="logo-s">
            <span className="red">♥</span>♠<span className="red">♦</span>♣
          </span>
          <b>Блот</b>
        </div>
        <nav>
          {MENU.map((m) => (
            <button key={m.page} className={`nav-item ${page === m.page ? 'on' : ''}`} onClick={() => go(m.page)}>
              <span className="nav-icon">{m.icon}</span>
              {m.label}
            </button>
          ))}
          <button
            className="nav-item"
            onClick={() => {
              setSettings(true)
              setDrawer(false)
            }}
          >
            <span className="nav-icon">⚙</span>
            Настройки
          </button>
        </nav>

        <div className="sidebar-foot">
          {userMenu && (
            <div className="user-menu">
              {isAdmin && (
                <button className={`nav-item ${page === 'users' ? 'on' : ''}`} onClick={() => go('users')}>
                  <span className="nav-icon">👥</span>
                  Пользователи
                </button>
              )}
              <button className="nav-item" onClick={logout}>
                <span className="nav-icon">⎋</span>
                Выйти
              </button>
            </div>
          )}
          <button className="user-chip" onClick={() => setUserMenu((x) => !x)} aria-expanded={userMenu}>
            <span className="avatar-s">{me.username.slice(0, 1).toUpperCase()}</span>
            <span className="user-name">
              {me.username}
              {isAdmin && <small>администратор</small>}
            </span>
            <span className="muted">{userMenu ? '▾' : '▴'}</span>
          </button>
        </div>
      </aside>

      <main className="content">
        <h1 className="page-title">{title}</h1>
        {error && (
          <div className="form-error" onClick={() => setError(undefined)}>
            {error}
          </div>
        )}
        {page === 'dashboard' && <DashboardPage key={route.arg ?? 'me'} userId={route.arg} />}
        {page === 'games' && <LobbyPage me={me} onEnter={enter} />}
        {page === 'history' && <HistoryPage />}
        {page === 'users' && <UsersPage onOpenDashboard={(id) => go(`dashboard/${id}`)} />}
      </main>

      {settings && <SettingsModal me={me} onClose={() => setSettings(false)} onSaved={setMe} />}
    </div>
  )
}
