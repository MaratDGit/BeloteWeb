import { useState } from 'react'
import { api, type Me } from './api'

export function LoginPage({ onLogin }: { onLogin: (me: Me) => void }) {
  const [username, setUsername] = useState(() => localStorage.getItem('belote-login') ?? '')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)

  async function submit(e: React.FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(undefined)
    try {
      const me = await api.login(username.trim(), password)
      localStorage.setItem('belote-login', username.trim())
      onLogin(me)
    } catch (err) {
      setError(String((err as Error).message ?? err))
      setPassword('')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="login-page">
      <form className="login-card" onSubmit={submit}>
        <div className="logo">
          <span className="red">♥</span>♠<span className="red">♦</span>♣
        </div>
        <h1>Блот</h1>
        <p className="subtitle">войдите, чтобы играть</p>
        <label className="field">
          <span>Имя пользователя</span>
          <input value={username} onChange={(e) => setUsername(e.target.value)} autoComplete="username" autoFocus maxLength={30} />
        </label>
        <label className="field">
          <span>Пароль</span>
          <input type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="current-password" maxLength={100} />
        </label>
        {error && <div className="form-error">{error}</div>}
        <button className="primary wide" type="submit" disabled={busy || !username.trim() || !password}>
          {busy ? 'Входим…' : 'Войти'}
        </button>
        <p className="muted small center">Нет аккаунта? Его создаёт администратор.</p>
      </form>
    </div>
  )
}
