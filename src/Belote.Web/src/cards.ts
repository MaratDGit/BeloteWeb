import type { CombinationInfo, EventView, ExplainFact, Explanation, GameSettings, LegalAction } from './api'

export const SUIT_SYMBOL: Record<string, string> = { C: '♣', D: '♦', H: '♥', S: '♠', NT: 'Бой' }
export const SUIT_NAME: Record<string, string> = { C: 'трефы', D: 'бубны', H: 'черви', S: 'пики', NT: 'без козыря' }
export const RANK_LABEL: Record<string, string> = { '9': '9', '10': '10', J: 'В', Q: 'Д', K: 'К', A: 'Т' }
const RANK_PLURAL: Record<string, string> = { '9': 'девятки', '10': 'десятки', J: 'валета', Q: 'дамы', K: 'короля', A: 'туза' }

export function parseCard(code: string) {
  return { rank: code.slice(0, -1), suit: code.slice(-1) }
}

export function cardLabel(code: string) {
  const { rank, suit } = parseCard(code)
  return `${RANK_LABEL[rank] ?? rank}${SUIT_SYMBOL[suit] ?? suit}`
}

export function isRedSuit(suit?: string) {
  return suit === 'H' || suit === 'D'
}

export function isRed(code: string) {
  return isRedSuit(code.slice(-1))
}

export function combinationName(c: CombinationInfo) {
  switch (c.kind) {
    case 'FourOfAKind':
      return `4 ${RANK_PLURAL[c.highRank] ?? c.highRank}`
    case 'Hundred':
      return 'Сто'
    case 'Fifty':
      return 'Пятьдесят'
    default:
      return 'Терц'
  }
}

export function combinationLabel(c: CombinationInfo) {
  if (c.hidden) return combinationName(c) // only the kind is known
  if (c.kind === 'FourOfAKind') return `${combinationName(c)} — ${c.value}`
  return `${combinationName(c)} ${c.suit ? SUIT_SYMBOL[c.suit] : ''} до ${RANK_LABEL[c.highRank]} — ${c.value}`
}

export function actionLabel(a: LegalAction) {
  switch (a.type) {
    case 'take':
      return 'Беру'
    case 'pass':
      return 'Пас'
    case 'choose':
      return `${a.suit === 'NT' ? 'Бой' : SUIT_SYMBOL[a.suit!]}${a.takeUpcard ? ' + карта' : ''}`
    case 'show':
      return 'Показать комбинации'
    case 'declare':
      return `Объявить: ${combinationLabel(a.combination!)}`
    case 'play':
      return `${cardLabel(a.card!)}${a.belote ? ' + Блот' : ''}`
    case 'concede':
      return 'Сбросить карты'
  }
}

/** What a player "says" — the text of the speech bubble above their seat. */
export function eventText(e: EventView, trump?: string): string {
  switch (e.type) {
    case 'take':
      return `Беру${e.card ? ` ${cardLabel(e.card)}` : ''}!`
    case 'pass':
      return 'Пас'
    case 'choose':
      return e.suit === 'NT'
        ? `Бой!${e.takeUpcard ? ' Беру карту' : ''}`
        : `Козырь ${SUIT_SYMBOL[e.suit!]}${e.takeUpcard ? ', беру карту' : ''}`
    case 'declare':
      // The first to declare says only the kind ("Пятьдесят"); the answer to the same kind names the high card, and
      // "с козырем" when the run is in the trump suit ("Пятьдесят до Т с козырем").
      return (
        (e.combinations ?? [])
          .map((c) =>
            !e.full || c.hidden || c.kind === 'FourOfAKind'
              ? combinationName(c)
              : `${combinationName(c)} до ${RANK_LABEL[c.highRank]}${trump && c.suit === trump ? ' с козырем' : ''}`,
          )
          .join(', ') + '!'
      )
    case 'show':
      return 'Показываю:'
    case 'belote':
      return 'Блот!'
    case 'rebelote':
      return 'Реблот!'
    case 'concede':
      return 'Сбрасываю карты'
  }
}

export const END_REASON: Record<string, string> = {
  score: 'набраны очки',
  timeout: 'вышло время',
  disconnect: 'игрок не вернулся',
  resign: 'игрок сдался',
}

export const BOT_LABEL: Record<string, string> = {
  expert: 'Сильный бот',
  greedy: 'Простой бот',
  random: 'Случайный бот',
  human: 'Бот «как человек»',
}

/** A bot of the dashboard: "expert", or "expert+hints" (the person played with the strong bot's hints: counted apart). */
export const botStatLabel = (bot: string) =>
  bot.endsWith('+hints') ? `${BOT_LABEL[bot.slice(0, -6)] ?? bot.slice(0, -6)} (с подсказками)` : (BOT_LABEL[bot] ?? bot)

export const comboLabel = (s: GameSettings) =>
  !s.combinationsEnabled ? 'без комбинаций' : s.fourOfAKindEnabled ? 'все' : s.hundredEnabled === false ? 'без 100 и 4 карт' : 'без 4 карт'

/** «30 с + 4:00»: seconds per move + the match reserve. */
export function timerText(s: GameSettings): string {
  return `${s.moveSeconds} с + ${Math.floor(s.reserveSeconds / 60)}:${String(s.reserveSeconds % 60).padStart(2, '0')}`
}

/** Short Russian description of game settings: «до 51 · все комбинации · 30 с + 4:00». */
export function settingsText(s: GameSettings): string {
  const combos = !s.combinationsEnabled
    ? 'без комбинаций'
    : s.fourOfAKindEnabled
      ? 'все комбинации'
      : s.hundredEnabled === false
        ? 'комбинации без 100 и 4 карт'
        : 'комбинации без 4 карт'
  const nt = s.allowNoTrump === false ? ' · без боя' : ''
  return `до ${s.targetScore} · ${combos}${nt} · ${timerText(s)}`
}

/** Label of an action from its id only ("play:QH+belote", "choose:H+take", "pass"). */
export function actionIdLabel(id: string): string {
  const [type, rest = ''] = id.split(':')
  switch (type) {
    case 'take':
      return 'Беру'
    case 'pass':
      return 'Пас'
    case 'choose': {
      const [suit, extra] = rest.split('+')
      return `${suit === 'NT' ? 'Бой' : SUIT_SYMBOL[suit]}${extra === 'take' ? ' + карта' : ' без карты'}`
    }
    case 'play': {
      const [card, extra] = rest.split('+')
      return `${cardLabel(card)}${extra === 'belote' ? ' + Блот' : ''}`
    }
    case 'show':
      return 'Показать комбинации'
    case 'concede':
      return 'Сбросить карты'
    case 'declare':
      return 'Объявить комбинацию'
    default:
      return id
  }
}

/** Short Russian description of the step itself ("Играет Д♥", "Берёт козырь"). */
export function stepText(s: { type: LegalAction['type']; card?: string; suit?: string; takeUpcard?: boolean; belote?: boolean; combination?: CombinationInfo }): string {
  switch (s.type) {
    case 'take':
      return 'Берёт предложенную карту'
    case 'pass':
      return 'Пас'
    case 'choose':
      return `${s.suit === 'NT' ? 'Бой' : `Козырь ${SUIT_SYMBOL[s.suit!]}`}${s.takeUpcard ? ', берёт карту' : ', без карты'}`
    case 'declare':
      return `Объявляет: ${combinationLabel(s.combination!)}`
    case 'show':
      return 'Показывает комбинации'
    case 'play':
      return `Ходит ${cardLabel(s.card!)}${s.belote ? ' и объявляет Блот' : ''}`
    case 'concede':
      return 'Сбрасывает карты'
  }
}

/** How the bot found out where a card is (BotNote.why), from the viewer's side. */
export function noteReasonText(why: string): string {
  if (why.startsWith('void:')) return `у вас нет карт масти ${SUIT_SYMBOL[why.slice(5)]} (вы не ответили на неё)`
  switch (why) {
    case 'took-upcard':
      return 'вы взяли открытую карту'
    case 'declared':
      return 'вы объявили комбинацию, в которую она входит'
    case 'belote':
      return 'вы сыграли первую карту Блота — вторая у вас'
    case 'no-trumps':
      return 'у вас нет козырей (не побили и не покозырили)'
    case 'no-higher-trump':
      return 'у вас нет козыря старше сыгранного'
    case 'not-belote':
      return 'вы сыграли вторую карту Блота и не сказали «Блот»'
    case 'run-end':
      return 'вы показали комбинацию без этой карты (с ней она была бы длиннее)'
    case 'declared-kind':
      return 'вы объявили комбинацию (только название), и по картам бота ей может быть только эта'
    case 'no-run':
      return 'вы не объявили комбинацию, а с этой картой у вас была бы последовательность'
    case 'no-fourth':
      return 'вы не объявили «каре», а с этой картой оно у вас было бы'
    case 'count-opp':
      return 'остальные карты посчитаны: больше им быть негде'
    case 'count-stock':
      return 'все ваши карты уже известны, остальные лежат в колоде'
    case 'upcard-out':
      return 'открытую карту никто не взял: козырь сменили, она не в игре'
    default:
      return why
  }
}

export function factText(f: ExplainFact): string {
  switch (f.code) {
    case 'void':
      return `нет карт масти ${SUIT_SYMBOL[f.arg!]} (не ответил на неё)`
    case 'no-trumps':
      return 'нет козырей (не побил и не покозырял)'
    case 'no-higher-trump':
      return 'нет козыря старше сыгранного'
    case 'hardly-trumps':
      return 'почти наверняка нет козырей (отдал 9 под валета)'
    case 'holds':
      return `точно есть ${cardLabel(f.arg!)}`
    case 'not-holds':
      return `нет ${cardLabel(f.arg!)} (сыграл вторую карту Блота, не сказав «Блот»)`
    case 'not-holds-silent-run':
      return `нет ${cardLabel(f.arg!)} (не объявил последовательность, а с ней она была бы)`
    case 'not-holds-silent-four':
      return `нет ${cardLabel(f.arg!)} (не объявил «каре», а с ней оно было бы)`
    case 'not-holds-run':
      return `нет ${cardLabel(f.arg!)} (показал последовательность без неё)`
    default:
      return f.code
  }
}

const num = (x: number) => (x >= 0 ? '+' : '−') + Math.abs(x).toFixed(1)

/** Plain-language reason of a bot's decision (the numbers are listed separately). */
export function explanationText(e: Explanation): string {
  switch (e.kind) {
    case 'forced':
      return 'Допустимый ход был один — выбора не было.'
    case 'declare':
      return 'Объявил комбинацию: это только добавляет очки, а соперник увидел бы эти карты при показе всё равно.'
    case 'show':
      return 'Показал комбинации: показ предлагается, только когда он засчитывается, поэтому он всегда выгоден.'
    case 'concede':
      return 'Раздача проиграна наверняка: даже все оставшиеся карты не дали бы выиграть. Сброс не меняет счёт и экономит время.'
    case 'heuristic':
      return 'Простой бот играет по готовым правилам (сила козыря, самая дешёвая карта, перебить как можно дешевле) и ничего не считает.'
    case 'humanbid':
      return 'Торгуется как люди: сила козыря (В 3, 9 3, Т 2, 10 1, К 2, Д 2, с открытой картой) — беру от 6; во втором круге называет сильнейшую масть. Правило подобрано по реальным торгам людей.'
    case 'random':
      return 'Случайный бот выбирает любой допустимый ход.'
    case 'bid': {
      const opts = e.options ?? []
      const best = opts.find((o) => o.chosen)
      const pass = e.passValue
      const lead = `Бот не видит ваших карт, поэтому ${e.samples} раз случайно «раздал» их соперника (с учётом того, что тот уже сказал) и в каждой раздаче разыграл партию до конца точной прикидкой. Комбинации соперника (терц, пятьдесят, сто, каре) тоже учтены: они следуют из ваших 6 карт и предложенной карты.`
      if (best && best.actionId === 'pass' && pass !== undefined)
        return `${lead} Ни один контракт не оказался лучше паса${e.margin ? ` хотя бы на ${+e.margin.toFixed(2)}` : ''}: пас в среднем даёт ${num(pass)}.`
      if (best && pass !== undefined)
        return `${lead} «${actionIdLabel(best.actionId)}» даёт в среднем ${num(best.value)}, пас — ${num(pass)}${e.margin ? `; контракт берут, только если он лучше паса больше чем на ${+e.margin.toFixed(2)}` : ''}.`
      return lead
    }
    case 'play': {
      const opts = e.options ?? []
      const [a, b] = opts
      const lead = e.samples > 0
        ? `Бот ${e.samples} раз случайно «раздал» скрытые карты соперника (с учётом всего, что тот показал) и в каждой раздаче точно досчитал партию до конца.`
        : `Конец раздачи: бот не раздавал карты случайно, а перебрал ${e.worlds ? `все ${e.worlds} возможных рук` : 'все возможные руки'} соперника (с учётом всего, что тот показал) и для каждой точно досчитал партию до конца, выбирая один ход для рук, которые он не может различить.`
      const decided = (e.pointsWeight ?? 0) > 0.5 ? ' Партия уже решена, поэтому бот просто берёт как можно больше очков раздачи.' : ''
      if (e.trumpRule) {
        const chosen = opts.find((o) => o.chosen)
        const card = `«${chosen ? actionIdLabel(chosen.actionId) : ''}»`
        switch (e.trumpRule) {
          case 'last':
            return `${lead} Все козыри — у бота или уже сыграны, у соперника козырей нет. Поэтому бот сыграл ${card}, а не козырь: последний козырь он бережёт, чтобы взять им последнюю взятку (+10).${decided}`
          case 'spare':
            return `${lead} Все козыри — у бота или уже сыграны, у соперника козырей нет. Поэтому бот сыграл ${card}, а не козырь: козырь и позже возьмёт любую взятку.${decided}`
          case 'safe':
            return `${lead} Козырной валет может быть у соперника, поэтому бот не рискует девяткой или тузом козыря и ходит ${card}. Рисковать он стал бы, только если бы без риска раздачу или партию не выиграть.${decided}`
          case 'draw':
            return `${lead} Козырь назначил бот, а у соперника ещё могут быть козыри: бот ходит ${card}, чтобы выбить их, раз это почти ничего не стоит.${decided}`
        }
      }
      if (e.tieMargin) {
        const chosen = opts.find((o) => o.chosen)
        return `${lead} Несколько ходов почти равноценны (разница меньше ${e.tieMargin}), поэтому бот сыграл самую дешёвую карту «${chosen ? actionIdLabel(chosen.actionId) : ''}»: козыри и ценные карты зря не тратятся.${decided}`
      }
      if (a && b) return `${lead} «${actionIdLabel(a.actionId)}» в среднем лучше всех: ${num(a.value)}, следующий вариант «${actionIdLabel(b.actionId)}» — ${num(b.value)}.${decided}`
      return lead + decided
    }
  }
}

/**
 * One short line of why the strong bot advises this action (the hint during a game): the numbers it compared, in plain words.
 * explanationText gives the whole reason.
 */
export function hintSummary(e: Explanation | undefined, label: (id: string) => string = actionIdLabel): string {
  if (!e) return ''
  const opts = e.options ?? []
  const best = opts.find((o) => o.chosen)
  const next = [...opts].filter((o) => !o.chosen).sort((a, b) => b.value - a.value)[0]
  switch (e.kind) {
    case 'forced':
      return 'Другого хода нет.'
    case 'declare':
      return 'Комбинацию стоит объявить: это только добавляет очки.'
    case 'show':
      return 'Покажите комбинации: показ засчитается.'
    case 'concede':
      return 'Раздача проиграна наверняка: сброс не меняет счёт.'
    case 'bid':
      if (best && e.passValue !== undefined && e.passValue !== null) {
        if (best.actionId === 'pass') {
          const top = opts.filter((o) => o.actionId !== 'pass').sort((a, b) => b.value - a.value)[0]
          return top
            ? `Пас даёт в среднем ${num(e.passValue)}, лучший контракт «${label(top.actionId)}» — ${num(top.value)}: мало.`
            : `Пас даёт в среднем ${num(e.passValue)}.`
        }
        return `«${label(best.actionId)}» даёт в среднем ${num(best.value)}, пас — ${num(e.passValue)}.`
      }
      return ''
    case 'play':
      if (e.tieMargin && best) return `Ходы почти равны: «${label(best.actionId)}» — самая дешёвая карта из них.`
      if (best && next) return `В среднем ${num(best.value)}, следующий вариант «${label(next.actionId)}» — ${num(next.value)}.`
      return ''
    default:
      return ''
  }
}

/**
 * The whole reason of a hint, said to the person the bot advises (explanationText speaks of the bot playing against you).
 * Empty when the short line says it all (forced, declare, show, concede).
 */
export function hintDetail(e: Explanation | undefined): string {
  if (!e) return ''
  const decided = (e.pointsWeight ?? 0) > 0.5 ? ' Партия уже решена, поэтому важны только очки этой раздачи.' : ''
  const values = 'Оценка — средний итог раздачи для вас в условных единицах (учтён и шанс выиграть всю партию).'
  switch (e.kind) {
    case 'bid': {
      const margin = e.margin ? ` Контракт стоит брать, только если он лучше паса больше чем на ${+e.margin.toFixed(2)}.` : ''
      return `Карты соперника неизвестны, поэтому бот ${e.samples} раз раздал их случайно (с учётом того, что соперник уже сказал) и в каждой раздаче точно доиграл её до конца. Комбинации обеих сторон учтены.${margin} ${values}`
    }
    case 'play': {
      const lead = e.samples > 0
        ? `Бот ${e.samples} раз случайно раздал скрытые карты соперника (с учётом всего, что тот показал) и в каждой раздаче точно досчитал её до конца.`
        : `Конец раздачи: бот перебрал ${e.worlds ? `все ${e.worlds} возможных рук` : 'все возможные руки'} соперника и для каждой точно досчитал раздачу до конца.`
      const card = e.options?.find((o) => o.chosen)
      const c = card ? `«${actionIdLabel(card.actionId)}»` : 'эту карту'
      const rule =
        e.trumpRule === 'last' ? ` У соперника козырей нет: ходите ${c}, а последний козырь берегите для последней взятки (+10).`
        : e.trumpRule === 'spare' ? ` У соперника козырей нет: ходите ${c}, козырь и позже возьмёт любую взятку.`
        : e.trumpRule === 'safe' ? ` Козырной валет может быть у соперника: не рискуйте девяткой или тузом козыря, ходите ${c}.`
        : e.trumpRule === 'draw' ? ` Козырь ваш, а у соперника ещё могут быть козыри: ходите ${c}, чтобы выбить их.`
        : e.tieMargin ? ` Несколько ходов почти равны, поэтому лучше самая дешёвая карта ${c}: козыри и ценные карты зря не тратятся.`
        : ''
      return `${lead}${rule}${decided} ${values}`
    }
    default:
      return ''
  }
}
