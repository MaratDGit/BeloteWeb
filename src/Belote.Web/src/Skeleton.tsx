import type { CSSProperties, ReactNode } from 'react'

/** One grey shimmering bar / block; a number = px. */
export function Sk({ w = '100%', h = 14, r, style }: { w?: number | string; h?: number | string; r?: number | string; style?: CSSProperties }) {
  return <span className="sk" style={{ width: w, height: h, borderRadius: r, ...style }} />
}

/** Holds the shapes of what is being loaded; a screen reader hears one «Загрузка». Appears after a moment, so a quick answer does not flash. */
export function Loading({ children, className = 'stack' }: { children: ReactNode; className?: string }) {
  return (
    <div role="status" aria-busy="true" aria-label="Загрузка" className={`sk-group ${className}`}>
      {children}
    </div>
  )
}

const times = (n: number) => Array.from({ length: n }, (_, i) => i)
// uneven widths look like text; fixed, so nothing jumps on a repaint
const WIDTHS = ['82%', '64%', '91%', '56%', '74%']

export function SkLines({ n = 3, h = 13 }: { n?: number; h?: number }) {
  return times(n).map((i) => <Sk key={i} w={WIDTHS[i % WIDTHS.length]} h={h} />)
}

export function TableSkeleton({ rows = 6, cols = 5 }: { rows?: number; cols?: number }) {
  return (
    <Loading className="sk-table">
      {times(rows + 1).map((r) => (
        <div key={r} className="sk-row" style={{ gridTemplateColumns: `repeat(${cols}, 1fr)` }}>
          {times(cols).map((c) => (
            <Sk key={c} w={r === 0 ? '45%' : WIDTHS[(r + c) % WIDTHS.length]} h={r === 0 ? 10 : 15} />
          ))}
        </div>
      ))}
    </Loading>
  )
}

/** Rows with a frame: users, saved games, bot versions. */
export function ListSkeleton({ n = 5, lines = 2 }: { n?: number; lines?: number }) {
  return (
    <Loading className="sk-list">
      {times(n).map((i) => (
        <div key={i} className="sk-item">
          <SkLines n={lines} />
        </div>
      ))}
    </Loading>
  )
}

/** A form: `fields` labels with their inputs. */
export function FormSkeleton({ fields = 3 }: { fields?: number }) {
  return (
    <Loading>
      <SkLines n={2} h={11} />
      {times(fields).map((i) => (
        <div key={i} className="stack" style={{ gap: 6 }}>
          <Sk w={140 + (i % 3) * 40} h={11} />
          <Sk h={36} r={8} />
        </div>
      ))}
      <Sk w={120} h={34} r={8} />
    </Loading>
  )
}

function Rates({ n = 3, className = 'rates' }: { n?: number; className?: string }) {
  return (
    <section className={`panel ${className}`}>
      <Sk w="45%" h={16} />
      {times(n).map((i) => (
        <div key={i} className="stack" style={{ gap: 7 }}>
          <Sk w={WIDTHS[i % WIDTHS.length]} h={12} />
          <Sk h={8} r={8} />
        </div>
      ))}
    </section>
  )
}

/** `toto`: the tab «Totogaming» has no list of the last games and other cards. */
export function DashboardSkeleton({ toto = false }: { toto?: boolean }) {
  return (
    <Loading className="dash-grid">
      <div className="dash-side">
        {!toto && <Rates n={5} className="" />}
        <Rates className="" />
      </div>
      <section className="panel">
        <Sk w="35%" h={16} />
        <div className="ring-wrap">
          <Sk w={130} h={130} r="50%" />
          <div className="stack">
            <Sk w={110} />
            <Sk w={110} />
          </div>
        </div>
      </section>
      <Rates />
      <Rates />
      <Rates />
      <section className="panel wide-panel">
        <Sk w="25%" h={16} />
        <div className="sk-columns">
          {times(14).map((i) => (
            <Sk key={i} h={`${35 + ((i * 37) % 60)}%`} r={5} />
          ))}
        </div>
      </section>
    </Loading>
  )
}

/** The whole site while the sign-in is being checked. */
export function ShellSkeleton() {
  return (
    <div className={`shell ${localStorage.getItem('belote-menu') === 'closed' ? 'collapsed' : ''}`}>
      <div className="topbar-m" />
      <aside className="sidebar" aria-hidden="true">
        <div className="brand">
          <b>BH</b>
        </div>
        <div className="stack">
          {times(3).map((i) => (
            <Sk key={i} h={34} r={9} />
          ))}
        </div>
      </aside>
      <main className="content">
        <Loading className="stack">
          {times(2).map((i) => (
            <section key={i} className="panel">
              <Sk w="30%" h={16} />
              <SkLines n={5} />
            </section>
          ))}
        </Loading>
      </main>
    </div>
  )
}

const Cards = ({ n }: { n: number }) => (
  <div className="sk-cards">
    {times(n).map((i) => (
      <Sk key={i} />
    ))}
  </div>
)

/** The card table while the connection opens; `children`: a message and the way back. */
export function GameSkeleton({ children }: { children?: ReactNode }) {
  return (
    <div className="game-page sk-game">
      <header className="topbar">
        <div className="brand">BH</div>
        {children}
      </header>
      <Loading className="sk-felt">
        <Cards n={6} />
        <Cards n={2} />
        <Cards n={6} />
      </Loading>
    </div>
  )
}

/** The mirror of the other site's table. */
export function MirrorSkeleton() {
  return (
    <Loading className="sk-mirror">
      <Cards n={6} />
      <Cards n={1} />
      <Cards n={6} />
    </Loading>
  )
}

/** A recognised hand: the hands' tabs, bids, both hands' cards, tricks. */
export function HandsSkeleton() {
  return (
    <Loading>
      <Sk w="60%" h={16} />
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
        {times(4).map((i) => (
          <Sk key={i} w={74} h={28} r={8} />
        ))}
      </div>
      <SkLines n={3} />
      <Cards n={7} />
      <Cards n={7} />
      <SkLines n={5} />
    </Loading>
  )
}

export function ReviewSkeleton() {
  return (
    <Loading className="sk-review">
      <div className="stack">
        {times(12).map((i) => (
          <Sk key={i} w={WIDTHS[i % WIDTHS.length]} h={18} />
        ))}
      </div>
      <div className="stack" style={{ gap: 28 }}>
        <Cards n={7} />
        <Cards n={2} />
        <Cards n={7} />
        <SkLines n={4} />
      </div>
    </Loading>
  )
}
