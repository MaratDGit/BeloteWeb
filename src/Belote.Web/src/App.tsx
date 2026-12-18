import { useCallback, useEffect, useRef, useState } from 'react'
import { api, loadTicket, saveTicket, type Me, type SeatTicket } from './api'
import { DashboardPage } from './Dashboard'
import { GameView } from './GameView'
import { HistoryPage } from './HistoryPage'
import { LobbyPage } from './LobbyPage'
import { LoginPage } from './LoginPage'
import { SettingsModal } from './SettingsModal'
import { LivePage, type LeaveGuard } from './LivePage'
import { UsersPage } from './UsersPage'

type Page = 'dashboard' | 'games' | 'history' | 'live' | 'users'

const ICONS: Record<string, string> = {
  dashboard: 'M4 13h6V4H4zM14 20h6V4h-6zM4 20h6v-3H4z',
  games: 'M12 3c-2 4-7 6-7 10 0 2.500 2 4 4 4 1.500 0 2.500-.800 3-1.800V20h-2h6h-2v-4.800c.500 1 1.500 1.800 3 1.800 2 0 4-1.500 4-4 0-4-5-6-7-10z',
  history: 'M3 12a9 9 0 1 0 3-6.700M3 4v5h5M12 7v5l3 2',
  settings: 'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM19 12l2-1.500-2-3.500-2.300.800a7 7 0 0 0-1.700-1L14.500 4h-4l-.500 2.800a7 7 0 0 0-1.700 1L6 7 4 10.500 6 12a7 7 0 0 0 0 2l-2 1.500 2 3.500 2.300-.800a7 7 0 0 0 1.700 1l.500 2.800h4l.500-2.800a7 7 0 0 0 1.700-1l2.300.800 2-3.500-2-1.500c.100-.700.100-1.300 0-2z',
  live: 'M3 12h3l2-6 4 12 3-9 2 3h4M12 21a9 9 0 1 0 0-18',
  users: 'M9 11a3.500 3.500 0 1 0 0-7 3.500 3.500 0 0 0 0 7zM2 20c0-3.500 3-6 7-6s7 2.500 7 6M16 4.500a3.500 3.500 0 0 1 0 6.500M18 14c2.500.500 4 2.500 4 6',
  logout: 'M9 4H5v16h4M16 8l4 4-4 4M20 12H9',
}

function Icon({ name }: { name: string }) {
  return (
    <svg className="nav-icon" viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden>
      <path d={ICONS[name]} />
    </svg>
  )
}

const MENU: { page: Page; label: string }[] = [
  { page: 'dashboard', label: 'Дашборд' },
  { page: 'games', label: 'Игры' },
  { page: 'history', label: 'История' },
  { page: 'live', label: 'Прямой эфир' },
]

function parseHash(): { page: Page; arg?: string } {
  const [p, arg] = location.hash.replace(/^#\/?/, '').split('/')
  return { page: (['dashboard', 'games', 'history', 'live', 'users'] as const).find((x) => x === p) ?? 'dashboard', arg }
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
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem('belote-menu') === 'closed')
  const toggleMenu = () => {
    localStorage.setItem('belote-menu', collapsed ? 'open' : 'closed')
    setCollapsed(!collapsed)
    setUserMenu(false)
  }
  const [error, setError] = useState<string>()
  const isAdmin = me.role === 'admin'

  // A page may hold the person back (the live mirror while its game is being recorded): it asks, then lets them go on.
  const guard = useRef<LeaveGuard | null>(null)
  const pass = useRef(false)
  const approved = useRef<string | null>(null) // an address change already allowed (the menu asked before)
  const setLeaveGuard = useCallback((g: LeaveGuard | null) => {
    guard.current = g
  }, [])
  /** Runs `leave` now, or after the page's question; true when the page holds it back for now. */
  const held = (leave: () => void) => {
    if (pass.current || !guard.current) return false
    return guard.current(() => {
      pass.current = true
      try {
        leave()
      } finally {
        pass.current = false
      }
    })
  }

  useEffect(() => {
    let current = location.hash
    const on = () => {
      const next = location.hash
      if (approved.current === next) {
        approved.current = null
        current = next
        setRoute(parseHash())
        return
      }
      // back / forward / a typed address: put the address back while the page asks
      if (
        held(() => {
          approved.current = next
          location.hash = next
        })
      ) {
        history.replaceState(null, '', current || '/')
        return
      }
      current = next
      setRoute(parseHash())
    }
    window.addEventListener('hashchange', on)
    return () => window.removeEventListener('hashchange', on)
    // eslint-disable-next-line react-hooks/exhaustive-deps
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
    setDrawer(false)
    setUserMenu(false)
    const to = `#/${p}`
    if (to === location.hash) return
    const move = () => {
      approved.current = to
      location.hash = to
    }
    if (held(move)) return
    move()
  }

  async function logout() {
    if (held(() => void logout())) return
    await api.logout().catch(() => {})
    setMe(null)
  }

  return (
    <div className={`shell ${collapsed ? 'collapsed' : ''}`}>
      <div className="topbar-m">
        <button className="ghost burger" onClick={() => setDrawer(true)} aria-label="Меню">
          ☰
        </button>
      </div>
      {drawer && <div className="drawer-backdrop" onClick={() => setDrawer(false)} />}

      <aside className={`sidebar ${drawer ? 'open' : ''}`}>
      <button className="ghost menu-toggle" onClick={() => (window.matchMedia('(max-width: 760px)').matches ? setDrawer(false) : toggleMenu())} aria-label={collapsed ? 'Открыть меню' : 'Закрыть меню'} title={collapsed ? 'Открыть меню' : 'Закрыть меню'}>
        <svg width="12" height="12" viewBox="0 0 12 12" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" style={{ display: 'block' }}>
          <path d={collapsed && !drawer ? 'M4.5 2l4 4-4 4' : 'M7.5 2l-4 4 4 4'} />
        </svg>
      </button>
        <div className="brand">
          <b>BH</b>
        </div>
        <nav>
          {MENU.map((m) => (
            <button key={m.page} className={`nav-item ${page === m.page ? 'on' : ''}`} onClick={() => go(m.page)} title={m.label}>
              <Icon name={m.page} />
              <span className="nav-label">{m.label}</span>
            </button>
          ))}
        </nav>

        <div className="sidebar-foot">
          {userMenu && (
            <div className="user-menu">
              <button
                className="nav-item"
                onClick={() => {
                  setSettings(true)
                  setUserMenu(false)
                  setDrawer(false)
                }}
              >
                <Icon name="settings" />
                <span className="nav-label">Настройки</span>
              </button>
              {isAdmin && (
                <button className={`nav-item ${page === 'users' ? 'on' : ''}`} onClick={() => go('users')}>
                  <Icon name="users" />
                  <span className="nav-label">Пользователи</span>
                </button>
              )}
              <button className="nav-item" onClick={logout}>
                <Icon name="logout" />
                <span className="nav-label">Выйти</span>
              </button>
            </div>
          )}
          <button className="user-chip" onClick={() => setUserMenu((x) => !x)} aria-expanded={userMenu}>
            <span className="avatar-s">{me.username.slice(0, 1).toUpperCase()}</span>
            <span className="user-name nav-label">
              {me.username}
              {isAdmin && <small>администратор</small>}
            </span>
            <span className="muted nav-label">{userMenu ? '▾' : '▴'}</span>
          </button>
        </div>
      </aside>

      <main className="content">
        {error && (
          <div className="form-error" onClick={() => setError(undefined)}>
            {error}
          </div>
        )}
        {page === 'dashboard' && <DashboardPage key={route.arg ?? 'me'} userId={route.arg} />}
        {page === 'games' && <LobbyPage me={me} onEnter={enter} />}
        {page === 'history' && <HistoryPage isAdmin={isAdmin} />}
        {page === 'live' && <LivePage isAdmin={isAdmin} meId={me.id} setLeaveGuard={setLeaveGuard} />}
        {page === 'users' && <UsersPage onOpenDashboard={(id) => go(`dashboard/${id}`)} />}
      </main>

      {settings && <SettingsModal me={me} onClose={() => setSettings(false)} onSaved={setMe} />}
    </div>
  )
}
