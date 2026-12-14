import { useCallback, useEffect, useState } from 'react'
import { api, type AdminUser } from './api'

/** Admin: add, stop / resume, change password, delete. */
export function UsersPage({ onOpenDashboard }: { onOpenDashboard?: (id: string) => void }) {
  const [users, setUsers] = useState<AdminUser[]>([])
  const [name, setName] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)

  const load = useCallback(() => api.users().then(setUsers).catch((e) => setError(String(e.message ?? e))), [])
  useEffect(() => {
    load()
  }, [load])

  async function act(f: () => Promise<unknown>) {
    setError(undefined)
    setBusy(true)
    try {
      await f()
      await load()
    } catch (e) {
      setError(String((e as Error).message ?? e))
    } finally {
      setBusy(false)
    }
  }

  async function add(e: React.FormEvent) {
    e.preventDefault()
    await act(async () => {
      await api.addUser(name, password)
      setName('')
      setPassword('')
    })
  }

  return (
    <div className="two-cols users-cols">
      <section className="panel">
        <h3>Пользователи</h3>
        <div className="user-list">
          {users.map((u) => (
            <div key={u.id} className={`user-row ${u.disabled ? 'off' : ''}`}>
              <div className="user-main">
                <b>{u.username}</b>
                {u.isAdmin && <span className="badge gold">админ</span>}
                {u.disabled && <span className="badge loss">остановлен</span>}
              </div>
              {!u.isAdmin && (
                <div className="user-actions">
                  <button className="secondary small" disabled={busy} onClick={() => act(() => api.setUserDisabled(u.id, !u.disabled))}>
                    {u.disabled ? 'Включить' : 'Остановить'}
                  </button>
                  <button
                    className="secondary small"
                    disabled={busy}
                    onClick={() => {
                      const pw = prompt(`Новый пароль для ${u.username}:`)
                      if (pw) act(() => api.setUserPassword(u.id, pw))
                    }}
                  >
                    Пароль
                  </button>
                  {onOpenDashboard && (
                    <button className="secondary small" onClick={() => onOpenDashboard(u.id)}>
                      Дашборд
                    </button>
                  )}
                  <button
                    className="danger small"
                    disabled={busy}
                    onClick={() => {
                      if (confirm(`Удалить пользователя ${u.username}?`)) act(() => api.removeUser(u.id))
                    }}
                  >
                    Удалить
                  </button>
                </div>
              )}
            </div>
          ))}
        </div>
        {error && <div className="form-error">{error}</div>}
      </section>

      <section className="panel">
        <h3>Новый пользователь</h3>
        <form onSubmit={add} className="stack">
          <label className="field">
            <span>Имя</span>
            <input value={name} onChange={(e) => setName(e.target.value)} maxLength={30} autoComplete="off" />
          </label>
          <label className="field">
            <span>Пароль</span>
            <input type="text" value={password} onChange={(e) => setPassword(e.target.value)} maxLength={100} autoComplete="off" />
          </label>
          <button className="primary wide" type="submit" disabled={busy || !name.trim() || password.length < 4}>
            Добавить
          </button>
          <p className="muted small">Остановленный пользователь не может войти, а его открытые входы закрываются. Пароль админа задаётся в appsettings.json.</p>
        </form>
      </section>
    </div>
  )
}
