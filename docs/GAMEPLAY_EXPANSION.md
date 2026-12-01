# Gameplay Expansion — чтобы доставка была интересной

Модуль для Delivery Simulator Demo 0.16.0 (Godot 4.6). Добавляет к каждой доставке
выбор, риск и историю, не трогая существующие правила: штатную награду игра платит
как раньше, модуль считает, сколько добавить сверху (или снять за остывшую еду).

## Что получает игрок

| Механика | Как работает | Зачем |
| --- | --- | --- |
| **Клиенты с характером** | У каждого заказа имя и характер: не спешит, торопится, всё проверяет, щедро платит. После вручения — оценка 1–5★ и реплика | Время и аккуратность начинают что-то значить |
| **Чаевые** | 4★ — чаевые, 5★ — двойные. Ставка зависит от характера, VIP ×3, ливень ×1,5 | Награда за мастерство, а не только за километры |
| **Серия** | Каждая доставка на 4–5★ растит серию: оплата ×1,05 … ×1,2. 1–2★, отказ или просрочка обнуляют | Желание «не сорвать серию» держит в напряжении |
| **Горячая еда** | После получения есть окно свежести, затем еда остывает: оплата падает до 60%, клиент снижает оценку. Предупреждения на 75% и 40% | Гонка со временем на обычных заказах |
| **Тяжёлая посылка** | Пешком ×0,6 скорости, без бега и прыжков, на велосипеде нельзя. Оплата ×1,3 | Выбор транспорта становится решением |
| **Адрес по подсказке** | Точный адрес скрыт: «где-то в Жилых кварталах, ~450 м к юго-востоку, вывеска на «Ж»». Маркер появляется в 45 м | Исследование города, который сейчас только фон |
| **Цепочка** | После первой точки появляются ещё 2 остановки рядом, каждая дороже на 15% | Длинные красивые маршруты |
| **VIP-клиент** | Появляется только в районах, где вы «Свой курьер», и при рейтинге от 4,3★. Строже ставит оценку, щедрые чаевые | Цель для репутации |
| **Репутация районов** | 0–100 очков в каждом районе: Новичок → Знакомый (+5%) → Свой курьер (+10%, VIP) → Легенда района (+15%) | Долгосрочная цель после 10 уровня |
| **Контракты смены** | 3 случайные цели на смену («Весь город», «Горячий конвейер», «Звёздная смена»…) с наградой | Каждая смена отличается |
| **Происшествия** | Ливень, ремонт дорог в районе, час пик. Меняют скорость транспорта, терпение клиентов и оплату | Город живой, решения меняются по ходу смены |

Все числа лежат в `assets/gameplay_expansion.json` и меняются без кода.

### Баланс

Цель — модуль добавляет к штатному доходу около четверти-трети, а не удваивает его.
Замер `balance_report.gd` (900 смен по 12 заказов, игрок средней аккуратности):

| Уровень | Прибавка | Из неё: заказы / чаевые / контракты | Средняя оценка |
| --- | --- | --- | --- |
| 2 | +27,6% | +14,7 / +6,3 / +6,6 | 3,61★ |
| 5 | +31,6% | +19,2 / +6,6 / +5,8 | 3,67★ |
| 8 | +32,7% | +19,8 / +6,9 / +5,9 | 3,70★ |

Основной вклад дают модификаторы заказов (≈17 пунктов), чаевые и контракты (≈13),
серия (≈5). Чтобы сделать мягче или щедрее, крутите `chance` модификаторов,
`tip_rate` характеров, `reward_money` контрактов и `streak.step`, затем перезапускайте
`balance_report.gd`.

## Файлы

```
GodotDemo/
  assets/gameplay_expansion.json         ← баланс и тексты
  scripts/shift_director.gd              ← единая точка входа для main.gd
  scripts/order_modifier_rules.gd        ← модификаторы заказа
  scripts/customer_rules.gd              ← клиенты, оценки, чаевые
  scripts/progression_rules.gd           ← серия, репутация, рейтинг
  scripts/contract_rules.gd              ← контракты смены
  scripts/city_incident_rules.gd         ← происшествия
  tests/gameplay_expansion.gd            ← автотесты (18 групп, 121 проверка)
  tests/gameplay_expansion_city.gd       ← тестовый город
  tests/gameplay_expansion_game.gd       ← модуль внутри настоящей игры (34 проверки)
  tools/simulate_shift.gd                ← демонстрация смены в консоли
  tools/balance_report.gd                ← средняя прибавка к доходу по сотням смен
```

## Статус

**Одиночная смена — подключено.** `main.gd` вызывает `ShiftDirector` при старте смены,
на доске заказов, при принятии, получении, вручении, отказе и просрочке экспресса;
`player.gd` получает ограничения тяжёлой посылки (`movement_limits`),
`vehicle_controller.gd` — замедление от происшествий (`speed_multiplier`),
`hud.gd` показывает клиента, бонусы, серию, рейтинг, контракты и итоги.
Прогресс (репутация районов, рейтинг) хранится в `profile.json`, ключ `expansion`.

**LAN — не подключено.** Там награды считает Host в `lan_authority.gd`; сетевые смены
работают как раньше.

**Тесты игры.** В `--test-mode` модуль выключен, чтобы прежние тесты с точными наградами
не менялись; `tests/gameplay_expansion_game.gd` включает его флагом `--expansion`
и проходит смену целиком: обычный заказ, адрес по подсказке, цепочку, тяжёлую посылку,
просрочку и итоги.

## Проверка

```
godot --headless --path GodotDemo --script tests/gameplay_expansion.gd -- --test-mode
godot --headless --path GodotDemo --script tests/gameplay_expansion_game.gd -- --test-mode --expansion
godot --headless --path GodotDemo --script tools/simulate_shift.gd -- 2026 6
godot --headless --path GodotDemo --script tools/balance_report.gd -- 300
```

Тест печатает `GAMEPLAY_EXPANSION_TESTS: N checks, 0 failures` и возвращает код 0; CI проверяет его в шаге «Verify expanded city and delivery generation». Симуляция печатает смену глазами игрока —
удобно показывать без запуска игры.

## Как устроено подключение (для LAN и доработок)

Модуль не знает о сцене: он получает данные и возвращает данные и тексты.
Точки ниже найдены по сообщениям, которые уже есть в `main.gd` сборки 0.16.0.

```gdscript
const ShiftDirector := preload("res://scripts/shift_director.gd")
var director := ShiftDirector.new()
var expansion_config := ShiftDirector.load_config()
var shift_clock := 0.0   # секунды от начала смены
```

| Момент в игре | Где сейчас (сообщение в main.gd) | Вызов |
| --- | --- | --- |
| Начало смены | там, где берётся `shift_seconds` и стартует «Обеденный час» | `director.start_shift(expansion_config, profile.get("expansion", {}), level, seed, shift_seconds, districts)` → показать `messages` |
| Доска заказов | после `city_order_rules` / `district_event_rules` | `orders = orders.map(director.decorate_order)`; в карточке показать `expansion.board_line` и `expansion.reward_preview` |
| Принятие | «Заказ принят. Идите к золотому маркеру…» | `director.accept(order, shift_clock, vehicle_id)` → `messages` в уведомления |
| Получение | «Коробка у вас. Доставьте ее…» | `director.pickup(shift_clock)` |
| Каждые 0,25 с | `_process` / `_physics_process` | `for e in director.update(shift_clock, player.global_position): hud.notice(e.message)` |
| Маркер и навигация | маркер доставки, `navigation_service` | показывать цель, только если `director.is_destination_visible()`; цель — `director.current_destination()` |
| Движение пешком | `player.gd` | применить `director.movement_constraints()` к скорости, бегу и прыжку |
| Сесть в транспорт | `vehicle_toggle` | если `not director.can_use_vehicle(id)` — «Тяжёлую посылку на этом не увезти» |
| Скорость транспорта | `vehicle_controller.gd` | `max_speed * director.vehicle_speed_multiplier(shift_clock, id)` |
| Вручение | «Доставка завершена! +%d ₸ · +%d XP%s%s» | см. ниже |
| Отказ | «Заказ отменен…» | `director.abandon(shift_clock)` |
| Просрочка экспресса | «Время экспресс-заказа вышло…» | `director.expire(shift_clock)` |
| Конец смены | экран «ИТОГИ СМЕНЫ» | `director.end_shift().lines` в итоги; `profile["expansion"] = director.export_profile()` и сохранить |

Вручение:

```gdscript
var result := director.deliver(shift_clock, {
	"base_reward": order.reward,          # то, что игра уже платит
	"base_xp": order.xp,
	"quality": order.get("quality", -1),  # хрупкий груз, иначе -1
	"vehicle": active_vehicle_id,         # "walking", "bicycle", …
	"chain_candidates": world.delivery_points(),  # [{id, name, position, district_id, district_name}]
})
profile.money += result.extra_money       # может быть отрицательным: остывшая еда
profile.xp += result.extra_xp
for line in result.messages:
	hud.notice(line)
if not result.continue_to.is_empty():
	# Цепочка: заказ остаётся в состоянии PickedUp, новая цель — result.continue_to
	set_delivery_target(result.continue_to.position, result.continue_to.name)
else:
	complete_order()  # как сейчас
```

### LAN

Награды в игре уже считает Host (`lan_authority.gd`). Так же и здесь: Host держит
`Dictionary` вида `peer_id → ShiftDirector`, вызывает те же методы и отправляет
клиенту `messages` в существующем канале уведомлений. Seed смены — `hash(session_id)`:
модификаторы, клиенты и происшествия выводятся из него и id заказа, поэтому
расписание происшествий одинаково у всех.

## Что уточнить у разработчика

- Названия полей заказа (`delivery_district_id`, `suggested_vehicle`, `distance`…)
  взяты из строк сборки 0.16.0. Если в коде они другие, правка — в `decorate_order` и `accept`.
- Север на мини-карте. Подсказки «к северу» считают, что север — это `-Z`.
  Если нет, нужно поменять знак в `compass_word`.
- Список точек для цепочки (`chain_candidates`) нужно собрать из `world.gd` / `city_layout.gd`.
