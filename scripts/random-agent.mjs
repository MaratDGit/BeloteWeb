// Example external agent: plays a whole match against the built-in bot over the HTTP API,
// choosing a random legal action. Proves that an outside program can play from observations only.
//
//   node scripts/random-agent.mjs [baseUrl] [bot]
//   node scripts/random-agent.mjs http://localhost:1859 greedy
//
// Protocol: docs/agent-protocol.md. No dependencies (Node 18+ fetch).

const base = process.argv[2] ?? 'http://localhost:1859'
const bot = process.argv[3] ?? 'greedy'

async function call(method, path, token, body) {
  const res = await fetch(base + path, {
    method,
    headers: {
      'content-type': 'application/json',
      ...(token ? { authorization: `Bearer ${token}` } : {}),
    },
    body: body ? JSON.stringify(body) : undefined,
  })
  const data = await res.json().catch(() => null)
  if (!res.ok) throw new Error(`${method} ${path} → ${res.status} ${JSON.stringify(data)}`)
  return data
}

const ticket = await call('POST', '/api/games', null, { name: 'random-agent', kind: 'agent', opponent: 'bot', bot })
console.log(`game ${ticket.gameId}, seat ${ticket.seat}`)

let obs = await call('GET', `/api/games/${ticket.gameId}/state`, ticket.token)
let moves = 0
while (obs.status !== 'Finished') {
  // Never give up a hand ("concede"): a random player would do it far too often.
  const actions = (obs.view.legalActions ?? []).filter((a) => a.type !== 'concede')
  if (obs.view.yourTurn && actions.length > 0) {
    const pick = actions[Math.floor(Math.random() * actions.length)]
    try {
      obs = await call('POST', `/api/games/${ticket.gameId}/actions`, ticket.token, {
        actionId: pick.id,
        expectedVersion: obs.view.version,
      })
      moves++
    } catch (e) {
      console.warn(String(e))
      obs = await call('GET', `/api/games/${ticket.gameId}/state`, ticket.token)
    }
  } else {
    // Long poll: returns as soon as anything changes (the bot moved), at most after 25 s.
    obs = await call('GET', `/api/games/${ticket.gameId}/state?since=${obs.revision}&waitMs=25000`, ticket.token)
  }
}

const v = obs.view
console.log(`finished after ${moves} moves, ${v.history.length} hands: scores ${v.scores.join(' : ')}, ` +
  `winner seat ${v.winner} (${v.winner === ticket.seat ? 'agent' : 'bot'}), reason ${v.endReason}`)
