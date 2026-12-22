const ICONS: Record<string, string> = {
  dashboard: 'M4 13h6V4H4zM14 20h6V4h-6zM4 20h6v-3H4z',
  games: 'M12 3c-2 4-7 6-7 10 0 2.500 2 4 4 4 1.500 0 2.500-.800 3-1.800V20h-2h6h-2v-4.800c.500 1 1.500 1.800 3 1.800 2 0 4-1.500 4-4 0-4-5-6-7-10z',
  history: 'M3 12a9 9 0 1 0 3-6.700M3 4v5h5M12 7v5l3 2',
  settings: 'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM19 12l2-1.500-2-3.500-2.300.800a7 7 0 0 0-1.700-1L14.500 4h-4l-.500 2.800a7 7 0 0 0-1.700 1L6 7 4 10.500 6 12a7 7 0 0 0 0 2l-2 1.500 2 3.500 2.300-.800a7 7 0 0 0 1.700 1l.500 2.800h4l.500-2.800a7 7 0 0 0 1.700-1l2.300.800 2-3.500-2-1.500c.100-.700.100-1.300 0-2z',
  live: 'M3 12h3l2-6 4 12 3-9 2 3h4M12 21a9 9 0 1 0 0-18',
  users: 'M9 11a3.500 3.500 0 1 0 0-7 3.500 3.500 0 0 0 0 7zM2 20c0-3.500 3-6 7-6s7 2.500 7 6M16 4.500a3.500 3.500 0 0 1 0 6.500M18 14c2.500.500 4 2.500 4 6',
  logout: 'M9 4H5v16h4M16 8l4 4-4 4M20 12H9',
}

export function Icon({ name }: { name: string }) {
  return (
    <svg className="nav-icon" viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden>
      <path d={ICONS[name]} />
    </svg>
  )
}
