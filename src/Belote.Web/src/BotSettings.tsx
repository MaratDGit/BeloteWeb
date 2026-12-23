import { useEffect, useState, type ReactNode } from 'react'
import { api, type BotVersion, type BotVersions, type ExpertOptions } from './api'
import { ListSkeleton } from './Skeleton'

type Num = {
  [K in keyof ExpertOptions]: ExpertOptions[K] extends number ? K : never
}[keyof ExpertOptions]
type Flag = {
  [K in keyof ExpertOptions]: ExpertOptions[K] extends boolean ? K : never
}[keyof ExpertOptions]

/** What the expert bot always does (not switchable): shown so the person sees everything it looks at. */
const ALWAYS: { title: string; hint: string; example: string }[] = [
  {
    title: 'Счёт карт',
    hint: 'Бот помнит, какие карты уже вышли. Все остальные — либо у вас, либо в прикупе (его размер известен).',
    example: 'Вышли все козыри, кроме валета, и валета нет у бота — значит, он у вас или в прикупе.',
  },
  {
    title: 'Масти и козыри соперника',
    hint: 'По тому, как вы ходите, бот узнаёт, чего у вас нет.',
    example: 'Ходили трефой, вы положили пику — значит, треф у вас больше нет. Не побили козырь козырем — старшего козыря у вас нет.',
  },
  {
    title: 'Взятая карта и объявления',
    hint: 'Что вы взяли или объявили, то у вас точно есть.',
    example: 'Вы взяли открытую даму червей — она у вас. Объявили терц — бот знает все три карты. Сказали «белот» — вторая из короля/дамы тоже у вас.',
  },
  {
    title: 'Учёт всех 24 карт',
    hint: 'Каждая из 24 карт получает место: у бота, вышла, вне игры, точно у вас, точно в прикупе или неизвестно. Противоречивые «улики» бот отбрасывает.',
    example: 'Бот знает 5 ваших карт из 9 — остальные 4 ваши карты выбираются из неизвестных, а всё прочее неизвестное считается прикупом.',
  },
  {
    title: 'Слова торговли',
    hint: 'Пас, «беру» и названная масть говорят о силе ваших козырей (мягко, не как закон). Не объявили комбинацию — вероятно, её нет.',
    example: 'Вы взяли карту сразу — скорее всего, у вас в этой масти сильные козыри (валет, девятка).',
  },
  {
    title: 'Выборка раздач и точный перебор',
    hint: 'Бот придумывает много возможных раздач ваших карт, не противоречащих всему выше, и в каждой точно просчитывает все ходы до конца руки. Выбирает ход с лучшим средним результатом.',
    example: 'Ходов три — для каждого бот считает средний итог по 400 раздачам и играет лучший.',
  },
  {
    title: 'Настоящий счёт руки',
    hint: 'Оценка идёт в реальных очках игры: порог заказчика, комбинации, белот, десятки, последняя взятка, капот.',
    example: 'Взятка на 5 очков может стоить меньше, чем сохранить козырь на последнюю взятку (+10).',
  },
]

function Group({ title, hint, children }: { title: string; hint?: string; children: ReactNode }) {
  return (
    <fieldset className="bot-group">
      <legend>{title}</legend>
      {hint && <p className="muted small">{hint}</p>}
      {children}
    </fieldset>
  )
}

function Text({ hint, example }: { hint: string; example?: string }) {
  return (
    <>
      <span className="muted small bot-hint">{hint}</span>
      {example && <span className="muted small bot-hint bot-example">Пример: {example}</span>}
    </>
  )
}

function Toggle({ label, hint, example, on, onChange }: { label: string; hint: string; example?: string; on: boolean; onChange: (v: boolean) => void }) {
  return (
    <label className="check bot-opt">
      <input type="checkbox" checked={on} onChange={(e) => onChange(e.target.checked)} />
      <span>
        {label}
        <Text hint={hint} example={example} />
      </span>
    </label>
  )
}

/** A rule with a size: the checkbox turns it on (the value is the suggested one) or off (0); when on, the value can be changed. */
function Margin({ label, hint, example, value, onValue, onWith, step = 0.1 }: { label: string; hint: string; example?: string; value: number; onValue: number; onWith: (v: number) => void; step?: number }) {
  return (
    <div className="bot-opt">
      <label className="check">
        <input type="checkbox" checked={value > 0} onChange={(e) => onWith(e.target.checked ? onValue : 0)} />
        <span>
          {label}
          <Text hint={hint} example={example} />
        </span>
      </label>
      {value > 0 && (
        <label className="bot-num">
          <span className="muted small">допустимая потеря, очков</span>
          <input type="number" min={0.01} step={step} value={value} onChange={(e) => onWith(Math.max(0.01, Number(e.target.value) || 0.01))} />
        </label>
      )}
    </div>
  )
}

function NumberField({ label, hint, example, value, min, max, step = 1, onChange }: { label: string; hint: string; example?: string; value: number; min: number; max: number; step?: number; onChange: (v: number) => void }) {
  return (
    <label className="field inline bot-opt">
      <span>
        {label}
        <Text hint={hint} example={example} />
      </span>
      <input type="number" min={min} max={max} step={step} value={value} onChange={(e) => onChange(Number(e.target.value))} />
    </label>
  )
}

const dateText = (iso: string) => new Date(iso).toLocaleString('ru-RU', { day: 'numeric', month: 'long', year: 'numeric', hour: '2-digit', minute: '2-digit' })

/** Settings → «Бот»: versions of the bot's settings (one active), and every option of the selected version. */
export function BotTab() {
  const [list, setList] = useState<BotVersions>()
  const [selId, setSelId] = useState<string>()
  const [o, setO] = useState<ExpertOptions>()
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [defaults, setDefaults] = useState<ExpertOptions>()
  const [confirmDelete, setConfirmDelete] = useState<BotVersion>()
  const [msg, setMsg] = useState<{ ok: boolean; text: string }>()

  function select(v: BotVersion) {
    setSelId(v.id)
    setO(v.options)
    setName(v.name)
    setDescription(v.description)
    setConfirmDelete(undefined)
  }

  function loaded(l: BotVersions, pick?: string) {
    setList(l)
    const v = l.versions.find((x) => x.id === pick) ?? l.versions.find((x) => x.id === l.activeId) ?? l.versions[0]
    if (v) select(v)
  }

  useEffect(() => {
    api.botVersions().then((l) => loaded(l)).catch((e) => setMsg({ ok: false, text: String((e as Error).message ?? e) }))
    api.expertDefaults().then(setDefaults).catch(() => {})
  }, [])

  async function run(action: () => Promise<BotVersions>, ok: string, pick?: (l: BotVersions) => string | undefined) {
    try {
      const l = await action()
      loaded(l, pick ? pick(l) : selId)
      setMsg({ ok: true, text: ok })
    } catch (e) {
      setMsg({ ok: false, text: String((e as Error).message ?? e) })
    }
  }

  if (!list || !o) return msg ? <p className="muted">{msg.text}</p> : <ListSkeleton n={4} lines={3} />
  const sel = list.versions.find((v) => v.id === selId)

  const set = (p: Partial<ExpertOptions>) => setO((cur) => (cur ? { ...cur, ...p } : cur))
  const flag = (key: Flag, label: string, hint: string, example?: string) => <Toggle label={label} hint={hint} example={example} on={o[key]} onChange={(v) => set({ [key]: v })} />
  const num = (key: Num, label: string, hint: string, min: number, max: number, step = 1, example?: string) => (
    <NumberField label={label} hint={hint} example={example} value={o[key]} min={min} max={max} step={step} onChange={(v) => set({ [key]: Number.isFinite(v) ? v : min })} />
  )
  const margin = (key: Num, onValue: number, label: string, hint: string, example?: string) => (
    <Margin label={label} hint={hint} example={example} value={o[key]} onValue={onValue} onWith={(v) => set({ [key]: v })} />
  )

  return (
    <div className="stack">
      <Group title="Версии бота" hint="У каждой версии свой полный набор настроек. Активна одна: все новые игры против бота идут с её настройками (у всех пользователей; текущие партии не меняются).">
        <div className="bot-versions">
          {list.versions.map((v) => (
            <div key={v.id} className={`bot-version ${v.id === selId ? 'on' : ''}`} onClick={() => select(v)}>
              <div className="bot-version-head">
                <b>{v.name}</b>
                {v.id === list.activeId && <span className="badge win">активна</span>}
                <span className="muted small">{dateText(v.createdAt)}</span>
              </div>
              {v.description && <div className="muted small">{v.description}</div>}
              <div className="row-buttons" onClick={(e) => e.stopPropagation()}>
                {v.id !== list.activeId && (
                  <button className="secondary small" onClick={() => run(() => api.activateBotVersion(v.id), `Активна «${v.name}». Новые игры против бота пойдут с её настройками.`, () => v.id)}>
                    Сделать активной
                  </button>
                )}
                {v.id !== list.activeId && (
                  <button className="danger small" onClick={() => setConfirmDelete(v)}>
                    Удалить
                  </button>
                )}
              </div>
              {confirmDelete?.id === v.id && (
                <div className="bot-confirm" onClick={(e) => e.stopPropagation()}>
                  <span>Удалить версию «{v.name}» со всеми её настройками? Это нельзя отменить.</span>
                  <div className="row-buttons">
                    <button className="danger small" onClick={() => run(() => api.deleteBotVersion(v.id), `Версия «${v.name}» удалена.`, (l) => (selId === v.id ? l.activeId : selId))}>
                      Да, удалить
                    </button>
                    <button className="secondary small" onClick={() => setConfirmDelete(undefined)}>
                      Отмена
                    </button>
                  </div>
                </div>
              )}
            </div>
          ))}
        </div>
      </Group>

      <Group title={sel ? `Настройки версии «${sel.name}»` : 'Настройки версии'} hint="Измените имя, описание или настройки ниже и нажмите «Сохранить». «Сохранить как новую» создаст новую версию с этими настройками.">
        <label className="field">
          <span>Имя</span>
          <input value={name} maxLength={80} onChange={(e) => setName(e.target.value)} />
        </label>
        <label className="field">
          <span>Описание</span>
          <textarea className="bot-desc" value={description} maxLength={1000} rows={2} onChange={(e) => setDescription(e.target.value)} />
        </label>
      </Group>

      <p className="muted small">
        Значения по умолчанию проверены на арене (много партий бота против бота); остальное — для экспериментов.
      </p>
      <p className="muted small">
        <b>Что такое «допустимая потеря».</b> Бот оценивает каждую карту средним результатом по многим воображаемым раздачам. Оценка немного «шумит», поэтому
        разница в 0,3 очка почти ничего не значит. «Допустимая потеря» — на сколько очков карта может быть хуже самой лучшей, чтобы бот всё же выбрал её по
        смыслу правила. Больше число — правило срабатывает чаще. Галочка снята = правило выключено.
      </p>

      <Group title="Что бот учитывает всегда" hint="Это основа игры бота, её не отключить.">
        {ALWAYS.map((a) => (
          <label key={a.title} className="check bot-opt">
            <input type="checkbox" checked disabled />
            <span>
              {a.title}
              <Text hint={a.hint} example={a.example} />
            </span>
          </label>
        ))}
      </Group>

      <Group title="Сила" hint="Больше раздач — точнее ходы, но бот думает дольше.">
        {num('playSamples', 'Раздач при розыгрыше', 'Сколько воображаемых раздач бот просчитывает на каждый ход.', 10, 2000, 10, '400 (по умолчанию) — примерно 0,1 с на ход; 1000 и больше — точнее, но заметно медленнее; 50 — быстро, но чаще ошибается.')}
        {flag('allHands', 'В конце руки — все возможные расклады', 'Когда возможных рук соперника не больше, чем «Раздач при розыгрыше», бот просчитывает каждую ровно один раз с её точным весом, а не берёт случайные с повторами. Дольше не становится. Проверяется на арене.', 'Осталось 5 взяток, у вас может быть 462 руки: при 1600 раздачах бот проверит все 462.')}
        {num('bidSamples', 'Раздач при торговле', 'То же для решения «брать / пас / какую масть».', 10, 800, 10, '120 по умолчанию; 40 — быстрее и чуть слабее.')}
      </Group>

      <Group title="Торговля">
        {flag('modelPass', 'Оценивать пас по тому, что будет дальше', 'Пас стоит не 0, а того, что произойдёт после него: вы можете взять, или я назову масть позже.', 'Рука средняя: если спасовать, вы, вероятно, возьмёте — и бот учтёт, что заказ достанется вам.')}
        {num('noTrumpFollowerMargin', 'Запас для «боя» без первого хода', '«Бой» (без козыря), когда первым ходите вы: у вас может быть длинная масть с тузом, и вы возьмёте подряд 5–6 взяток. Бот берёт «бой» без первого хода, только если он лучше других вариантов минимум на столько очков. 0 — выключено, бой оценивается как обычно.', 0, 10, 0.5, '0 (по умолчанию). 1–3 — осторожнее с боем, когда ходить первым вам. Если бот ходит первым, ничего не меняется.')}
        {num('bidMargin', 'Запас для заказа', 'Бот берёт карту, только если заказ лучше паса хотя бы на столько очков. Больше — осторожнее, меньше — смелее.', -5, 5, 0.1, '0,5 (по умолчанию): берёт при выигрыше от 0,5 очка; 2 — берёт только очень сильные руки; 0 — берёт и при малейшем плюсе.')}
        {flag('humanOpponent', 'Вы торгуетесь «как человек»', 'Бот считает, что вы берёте и называете масть по простому правилу людей (сила козырей от 6), а не по своей мягкой модели. Пороги ниже тогда не нужны.', 'Правило подобрано по вашим настоящим заявкам: совпадает в 96% случаев первого круга.')}
        {!o.humanOpponent && num('opponentTakeThreshold', 'Когда вы берёте карту (1-й круг)', 'Как сильные козыри бот считает нужными, чтобы вы взяли. Меньше число — бот думает, что вы берёте «смелее».', 0, 12, 0.25, 'По умолчанию 5,25. Поставьте 4,5, если вы берёте и на слабых руках — бот будет ждать этого.')}
        {!o.humanOpponent && num('opponentChooseThreshold', 'Когда вы называете масть (2-й круг)', 'То же для второго круга торговли.', 0, 12, 0.25, 'По умолчанию 5,0.')}
        {!o.humanOpponent && flag('thresholdsInInference', 'Те же пороги — и для вывода о вашей руке', 'Пороги выше бот применяет, когда угадывает, возьмёте ли вы после его паса. С галочкой он и по уже сказанному вами («беру», «пас», масть) судит о ваших картах по тем же порогам, а не по встроенным числам. Проверяется на арене.', 'Порог 4,5: вы взяли — бот не ждёт у вас очень сильных козырей, ведь вы берёте и на средних.')}
        {flag('forcedBidInference', 'Вынужденный заказ ничего не говорит', 'Сдающий обязан взять валета, если первый спасовал, и обязан назвать масть во втором круге. Такой заказ бот не считает признаком сильной руки; из вынужденного выбора масти он берёт только то, что эта масть у вас лучшая.', 'Открыт валет, бот спасовал, вы обязаны взять — бот не решит, что у вас сильные козыри.')}
        {flag('noTrumpPassInference', 'Пас во 2-м круге — отказ и от «боя»', 'Если вы спасовали во втором круге, вы отказались и от мастей, и от «боя» (когда он разрешён). Бот учитывает, что сильного «боя» (тузов и десяток) у вас скорее нет.', 'Вы спасовали во 2-м круге — бот считает, что трёх тузов у вас скорее нет.')}
        {flag('exactBidReading', 'Точное чтение торговли', 'Торговались вы только с первыми 6 картами, а играете с 9. С галочкой бот перебирает, какие 6 из 9 карт могли быть у вас на торговле, и усредняет. Без неё — грубо делит силу всей руки. Проверяется на арене.', 'Вы взяли девятку: она считается полностью, а остальные козыри — с поправкой на то, что могли прийти уже после торговли.')}
      </Group>

      <Group title="Матч">
        {flag('matchAware', 'Играть на победу в матче, а не только в руке', 'Результат руки оценивается шансом выиграть всю партию: счёт, у кого сдача, до скольких играем.', 'Счёт 48:20 до 51 — бот не рискует ради лишних очков, ему хватит маленького результата. При 20:48 — идёт на риск.')}
        {o.matchAware && flag('scaledMargins', 'Потери — в очках руки при любом счёте', 'При игре на матч бот сравнивает ходы по шансу выиграть матч. У самой цели одно очко руки стоит в шансах гораздо больше, в решённом матче — меньше. С галочкой все «допустимые потери» и запасы пересчитываются по текущему счёту, чтобы 1 очко везде значило 1 очко руки. Проверяется на арене.', 'Счёт 45:40 до 51: без галочки потеря 1,0 почти никогда не срабатывает, с галочкой — как в начале матча.')}
        {o.matchAware && flag('pointsWhenDecided', 'Набирать очки, когда матч решён', 'Когда победа или поражение почти ясны, шансы уже не изменить — тогда бот просто берёт как можно больше очков.', 'Уже 50:5 — бот спокойно доигрывает за максимум очков вместо «страховки».')}
        {margin('tieMargin', 0.02, 'Не тратить козырь зря', 'Ходы, почти равные по оценке (разница не больше потери), бот считает одинаковыми и играет самую дешёвую карту. На арене прироста не дало.', 'Козырь и туз другой масти дают почти одинаковый результат — бот сыграет туз, а козырь оставит.')}
      </Group>

      <Group title="Что бот выводит о вашей руке">
        {flag('beloteInference', 'Белот', 'Если вы сыграли короля или даму козыря без слова «белот», а вторая карта ещё не вышла, значит, второй у вас нет.', 'Вы пошли королём козыря молча, дама не вышла — бот решает, что дамы козыря у вас нет.')}
        {flag('runInference', 'Видимая серия', 'Объявленная и показанная серия не может быть длиннее: карты по краям её у вас нет.', 'Показали терц 10-В-Д — бот знает, что у вас нет ни 9, ни К этой масти (иначе серия была бы длиннее).')}
        {flag('kindInference', 'Список возможных комбинаций', 'Первый ходящий объявляет только название («терц», «каре»), без карт. Бот смотрит на свои 9 карт и составляет список комбинаций этого названия, которые у вас ещё могут быть (карты бота и сыгранные исключают варианты). Если вариант один — его карты известны ещё до первого хода; если несколько — бот выбирает среди них, а общие карты всех вариантов считает точно вашими.', 'Вы объявили «каре». У бота есть 9, 10, В и Д — значит, у вас может быть каре только из К или Т. Если останется одно возможное — бот знает все ваши 4 карты сразу.')}
        {flag('declarationInference', 'Что вы не объявили', 'Игрок объявляет всё, что у него есть. Сыграл три девятки и не объявил «каре» — четвёртой нет. Сыграл В и 10 одной масти без терца — нет ни 9, ни Д. Сыграл Блот (К и Д козыря) без терца — нет ни В, ни Т той масти. Не работает там, где вы могли промолчать, потому что объявление бота старше (если вы ходили первым, вы объявляли вслепую — тогда работает всегда).', 'Вы сыграли 9♥, 9♠, 9♦ и не сказали «каре» — бот решит, что 9♣ у него нет (в колоде). Бот объявил «каре девяток», вы сыграли три десятки без каре — бот ничего не решит: ваше каре десяток всё равно младше.')}
        {flag('nineInference', '9 козыря под валета', 'Бот пошёл валетом козыря, а вы отдали 9 (14 очков). Другой козырь вы отдали бы охотнее, поэтому бот считает, что козырей у вас почти наверняка больше нет. Не на все 100%: в сохранённых партиях люди изредка отдавали 9, имея туза или 10. Если козырь у вас всё же появится, бот забывает этот вывод.', 'Бот сыграл В♥, вы ответили 9♥ — бот не тратит козыри, чтобы выбить ваши, и почти не ждёт, что вы побьёте козырем.')}
        {flag('playInference', 'По вашим сбросам', 'Когда вы отдаёте взятку, люди обычно кидают самую дешёвую карту; бот делает из этого вывод. Выключено: прироста на арене нет.', 'Вы бросили десятку, хотя были король и дама той же масти — бот решит, что скорее всего их у вас нет.')}
        {flag('quietDeclarations', 'Право промолчать', 'Если первым объявлял бот и его комбинация старше вашей, вы могли промолчать: ваша всё равно не засчитается. Тогда бот не считает ваше молчание признаком того, что комбинации у вас нет.', 'Бот объявил «пятьдесят», вы промолчали — бот не исключает, что у вас есть терц.')}
        {o.playInference && num('discardTemperature', 'Строгость вывода по сбросам', 'Больше число — бот меньше верит такому выводу (вы могли сбросить по стратегии).', 0.5, 20, 0.5, 'По умолчанию 4. 10 — почти не верит; 1 — верит почти полностью.')}
      </Group>

      <Group title="Розыгрыш">
        {margin('keepLastTrumpMargin', 1, 'Беречь последний козырь', 'Все козыри у бота или уже вышли — значит, у вас козырей нет. Тогда последний козырь лучше оставить на последнюю взятку (+10 очков), если ход им сейчас не лучше больше чем на потерю.', 'У бота последний козырь и туз другой масти. Туз можно побить, козырь — нет; бот сыграет туз сейчас, а козырь возьмёт последнюю взятку.')}
        {flag('voidTrumpControl', 'Козыри, когда у вас их нет', 'Если вы один раз не ответили козырем на козырный ход, бот считает, что козырей у вас больше нет (остальные лежат в колоде). Тогда его козыри — верные взятки, и он не выкладывает их подряд, а бережёт, чтобы бить ваши тузы и взять последнюю взятку. Работает, только если включено «Беречь последний козырь» или «Не тратить козырь». Признаки: вы не ответили на козырный ход, или у вас не было масти и вы не побили козырем, или все оставшиеся козыри точно в колоде. На арене пока разницы не видно (редкая ситуация).', 'У бота В-10-Д-К козыря, вы не ответили козырем. Выключено: бот может выложить все четыре подряд. Включено: сначала ходит старшими картами других мастей и бьёт козырем ваши тузы.')}
        {margin('spareTrumpMargin', 0.3, 'Не тратить козырь, когда их несколько', 'То же с двумя и более козырями: козырь не тратится, если другая карта хуже лучшего хода не больше чем на потерю (козырь возьмёт взятку и позже).', 'Два козыря и десятка другой масти. Если десятка почти так же хороша, бот сыграет её, а козыри оставит.')}
        {margin('safeTrumpMargin', 1, 'Без рискованного хода козырем', 'Пока валет козыря может быть у вас, бот не ходит девяткой и тузом козыря, если есть другой козырь: валет их заберёт (14 и 11 очков).', 'У бота козыри 9 и дама, валет козыря не вышел. Бот ходит дамой, а не девяткой: валет у вас забрал бы девятку (14 очков).')}
        {margin('drawTrumpMargin', 0.5, 'Выбивать козыри', 'В своём контракте, пока у вас могут быть козыри, бот ходит безопасным козырем, чтобы вытянуть их, если это стоит не больше потери.', 'Бот заказал червей, у него несколько козырей — начинает с козыря, пока не выбьет ваши.')}
        {margin('hideMargin', 0.3, 'Скрывать информацию', 'При почти равной оценке бот ходит картой, о которой вы уже знаете (из объявленной комбинации), а не «новой», выдающей лишнее.', 'Объявлен терц В-Д-К: если оценки равны, бот ходит валетом, а не девяткой той же масти (девятка раскрыла бы, что она у него).')}
        {flag('smartDeclare', 'Умное объявление', 'Бот не объявляет комбинацию, если ваши объявления заведомо старше и его всё равно не засчитают (иначе он только покажет свои карты).', 'Вы объявили «сто», у бота только терц — он промолчит.')}
        {flag('strictMargins', 'Потери не складываются', 'Каждое правило розыгрыша сравнивает свою карту с лучшим ходом по расчёту. Без галочки правила идут друг за другом, и каждое может уступить ещё свою «потерю» сверх предыдущего.', 'Безопасный козырь хуже лучшего хода на 0,8, «выбить козыри» ещё на 0,4: без галочки бот согласится на потерю 1,2, с галочкой — нет.')}
      </Group>

      <Group title="Концовка" hint="Поиск по всем возможным вашим рукам вместо отдельных воображаемых раздач (на арене прироста нет).">
        {num('infoSetTricks', 'Включать, когда у бота не больше N карт', '0 — выключено. Иначе в последних взятках бот перебирает все ваши возможные руки. Этот расчёт точный, поэтому правила «почти равные ходы» и правила козырей здесь не нужны и не применяются (они исправляют неточность обычного расчёта); «Скрывать информацию» работает.', 0, 9, 1, '3 — последние 3 взятки считаются «по всем вашим рукам».')}
        {o.infoSetTricks > 0 && num('infoSetMaxWorlds', 'Максимум возможных рук', 'Если рук больше — используется обычная выборка (иначе слишком долго).', 10, 2000, 10, 'По умолчанию 400.')}
      </Group>

      <div className="sticky-foot">
        {msg && <div className={msg.ok ? 'form-ok' : 'form-error'}>{msg.text}</div>}
        <div className="row-buttons">
          <button className="primary" disabled={!sel} onClick={() => sel && run(() => api.updateBotVersion(sel.id, name, description, o), `Версия «${name.trim()}» сохранена.`)}>
            Сохранить
          </button>
          <button
            className="secondary"
            onClick={() => {
              const n = name.trim() && name.trim() !== sel?.name ? name.trim() : `Версия ${list.versions.length + 1}`
              run(() => api.createBotVersion(n, description, o), `Создана версия «${n}». Чтобы бот играл по ней, сделайте её активной.`, (l) => l.versions[l.versions.length - 1]?.id)
            }}
          >
            Сохранить как новую
          </button>
          <button className="secondary" disabled={!defaults} onClick={() => defaults && setO(defaults)}>
            Значения по умолчанию
          </button>
        </div>
      </div>
    </div>
  )
}
