import type { LiveHands } from '../api'
import { commentary } from '../liveCommentary'
import { hintRemark, type AgentHint } from '../hintRemark'

/*
 * The desktop bot of the agent (tools/Belote.Agent/DesktopBot.cs) says the same lines as the site's bot commentators: the agent
 * runs this file in its JavaScript engine (Jint) and calls `beloteCommentary(json of the recognised game)`, which answers the
 * lines as JSON. Built by `npm run build:desktop` into tools/Belote.Agent/Bot/ and embedded in the agent's exe.
 */
;(globalThis as unknown as { beloteCommentary: (json: string) => string }).beloteCommentary = (json) =>
  JSON.stringify(commentary(JSON.parse(json) as LiveHands))

/** The strong bot's hint for the person's game with hints on this site (GET /api/agent/hint): a line as JSON, or "null". */
;(globalThis as unknown as { beloteHint: (json: string) => string }).beloteHint = (json) =>
  JSON.stringify(hintRemark(JSON.parse(json) as AgentHint))
