import type { CSSProperties } from 'react'
import { RANK_LABEL, SUIT_SYMBOL, isRed, parseCard } from './cards'

interface Props {
  code?: string
  back?: boolean
  size?: 'sm' | 'md' | 'lg'
  playable?: boolean
  dimmed?: boolean
  trump?: boolean
  tag?: string
  className?: string
  style?: CSSProperties
  onClick?: () => void
}

/** A card face (corners + big suit) or a card back. Pure CSS, no images. */
export function PlayingCard({ code, back, size = 'md', playable, dimmed, trump, tag, className = '', style, onClick }: Props) {
  if (back || !code)
    return (
      <div className={`pcard back ${size} ${className}`} style={style}>
        <div className="back-pattern" />
      </div>
    )
  const { rank, suit } = parseCard(code)
  const r = RANK_LABEL[rank] ?? rank
  const s = SUIT_SYMBOL[suit] ?? suit
  return (
    <div
      className={`pcard face ${size} ${isRed(code) ? 'red' : 'black'} ${playable ? 'playable' : ''} ${dimmed ? 'dimmed' : ''} ${trump ? 'trump' : ''} ${className}`}
      style={style}
      onClick={playable ? onClick : undefined}
      role={playable ? 'button' : undefined}
      aria-label={code}
      title={code}
    >
      <div className="corner tl">
        <span>{r}</span>
        <span>{s}</span>
      </div>
      <div className="pip">{s}</div>
      <div className="corner br">
        <span>{r}</span>
        <span>{s}</span>
      </div>
      {tag && <div className="ctag">{tag}</div>}
    </div>
  )
}
