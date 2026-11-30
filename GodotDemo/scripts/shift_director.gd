extends RefCounted
## Режиссёр смены: связывает модификаторы, клиентов, серию, репутацию,
## контракты и происшествия. Один экземпляр на курьера.
## В LAN экземпляры живут на Host (как сейчас lan_authority считает награды),
## клиентам уходят только результаты и тексты.
##
## Время везде: секунды от начала смены (float), а не системные часы.
## Так расчёт детерминирован и одинаков у Host и в тестах.

const Mods := preload("res://scripts/order_modifier_rules.gd")
const Customers := preload("res://scripts/customer_rules.gd")
const Progression := preload("res://scripts/progression_rules.gd")
const Contracts := preload("res://scripts/contract_rules.gd")
const Incidents := preload("res://scripts/city_incident_rules.gd")

const CONFIG_PATH := "res://assets/gameplay_expansion.json"
const PROFILE_VERSION := 1

var config: Dictionary = {}
var shift_seed: int = 0
var level: int = 1

# Между сменами (сохраняется в профиле, ключ "expansion")
var district_reputation: Dictionary = {}
var rating_history: Array = []
var best_streak_ever: int = 0

# Текущая смена
var streak: int = 0
var best_streak: int = 0
var contracts: Array = []
var incidents: Array = []
var active: Dictionary = {}
var stats: Dictionary = {}
var _announced_incident: String = ""
var _district_names: Dictionary = {}


static func load_config(path: String = CONFIG_PATH) -> Dictionary:
	if not FileAccess.file_exists(path):
		push_warning("gameplay_expansion: config not found: %s" % path)
		return {}
	var parsed = JSON.parse_string(FileAccess.get_file_as_string(path))
	if parsed is Dictionary:
		return parsed
	push_warning("gameplay_expansion: config is not a JSON object: %s" % path)
	return {}


# --- Смена -------------------------------------------------------------------

## districts: Array[Dictionary] {id, name}; shift_seconds <= 0 — смена без ограничения.
func start_shift(cfg: Dictionary, profile_data: Dictionary, courier_level: int, seed_value: int, shift_seconds: float, districts: Array) -> Dictionary:
	config = cfg
	shift_seed = seed_value
	level = courier_level
	import_profile(profile_data)
	streak = 0
	best_streak = 0
	active = {}
	_announced_incident = ""
	_district_names = {}
	for d in districts:
		_district_names[String(d.get("id", ""))] = String(d.get("name", ""))
	stats = {
		"deliveries": 0,
		"stars_total": 0,
		"tips": 0,
		"extra_money": 0,
		"contract_money": 0,
		"contract_xp": 0,
		"reputation_start": district_reputation.duplicate(),
	}
	contracts = Contracts.pick_for_shift(config, level, _rng("contracts"))
	incidents = Incidents.build_schedule(config, shift_seconds, _rng("incidents"), districts)
	var lines: Array = ["Контракты смены:"]
	for c in contracts:
		lines.append("• %s — %s (+%d ₸)" % [c.title, c.description, int(c.reward_money)])
	return {"contracts": contracts, "incidents": incidents, "messages": lines}


func end_shift() -> Dictionary:
	var deliveries: int = int(stats.get("deliveries", 0))
	var avg: float = float(stats.get("stars_total", 0)) / float(deliveries) if deliveries > 0 else 0.0
	best_streak_ever = maxi(best_streak_ever, best_streak)
	var lines: Array = []
	if deliveries > 0:
		lines.append("Средняя оценка: %.1f★ · лучшая серия: %d · чаевые: %d ₸" % [avg, best_streak, int(stats.get("tips", 0))])
	for c in contracts:
		lines.append(Contracts.progress_text(c))
	var start: Dictionary = stats.get("reputation_start", {})
	for district_id in district_reputation:
		var before: int = int(start.get(district_id, 0))
		var after: int = int(district_reputation[district_id])
		if after != before:
			lines.append("Репутация «%s»: %+d (%s)" % [_district_names.get(district_id, district_id), after - before, Progression.tier_info(config, after).name])
	return {
		"deliveries": deliveries,
		"average_stars": avg,
		"best_streak": best_streak,
		"tips": int(stats.get("tips", 0)),
		"contracts_done": contracts.filter(func(c): return c.done).size(),
		"lines": lines,
	}


# --- Заказы ------------------------------------------------------------------

## Добавляет к заказу из city_order_rules ключ "expansion": модификаторы, клиент, превью награды.
## Ожидаемые поля заказа: id, type, distance, reward, delivery_district_id, delivery_district,
## delivery_name, pickup_position, delivery_position, suggested_vehicle.
func decorate_order(order: Dictionary) -> Dictionary:
	var district_id: String = String(order.get("delivery_district_id", ""))
	var tier: Dictionary = Progression.tier_info(config, int(district_reputation.get(district_id, 0)))
	var context := {
		"level": level,
		"district_tier": int(tier.tier),
		"rating": Progression.average_rating(rating_history),
		"rating_votes": rating_history.size(),
	}
	var r := _rng("order:%s" % str(order.get("id", "")))
	var mods: Array = Mods.roll(config, order, context, r)
	var customer: Dictionary = Customers.generate(config, r)
	var effects: Dictionary = Mods.combined_effects(config, mods)
	var preview: int = roundi(float(order.get("reward", 0)) * float(effects.reward_multiplier) * (1.0 + float(tier.reward_bonus)))
	var tags: Array = effects.tags
	var board_line: String = "%s (%s)" % [customer.name, customer.mood_name]
	if not tags.is_empty():
		board_line = "%s · %s" % [" · ".join(tags), board_line]
	var decorated: Dictionary = order.duplicate(true)
	decorated["expansion"] = {
		"modifiers": mods,
		"customer": customer,
		"effects": effects,
		"reward_preview": preview,
		"district_tier": tier,
		"clue": Mods.mystery_clue(order) if mods.has(Mods.MYSTERY) else "",
		"board_line": board_line,
	}
	return decorated


func accept(order: Dictionary, now: float, vehicle: String = "walking") -> Dictionary:
	var decorated: Dictionary = order if order.has("expansion") else decorate_order(order)
	var expansion: Dictionary = decorated.expansion
	var effects: Dictionary = expansion.effects
	var destination := {
		"id": String(decorated.get("delivery_id", "")),
		"name": String(decorated.get("delivery_name", "")),
		"position": _vec(decorated.get("delivery_position", Vector3.ZERO)),
		"district_id": String(decorated.get("delivery_district_id", "")),
		"district_name": String(decorated.get("delivery_district", "")),
	}
	var incident: Dictionary = Incidents.effects_at(config, incidents, now, destination.district_id, vehicle)
	var expected: float = Customers.expected_seconds(config, float(decorated.get("distance", 0.0)), String(decorated.get("suggested_vehicle", "walking")), float(incident.expected_time_multiplier))
	active = {
		"order": decorated,
		"modifiers": expansion.modifiers,
		"effects": effects,
		"customer": expansion.customer,
		"accepted_at": now,
		"picked_at": -1.0,
		"leg_started_at": now,
		"expected": expected,
		"destination": destination,
		"revealed": not bool(effects.hides_destination),
		"warned": [],
		"fresh_window": 0.0,
		"chain_index": 0,
		"leg_reward": 0,
		"visited": [destination.id],
	}
	var customer: Dictionary = expansion.customer
	var messages: Array = ["Заказ от %s (%s): «%s»" % [customer.name, customer.mood_name, customer.request]]
	for text in effects.descriptions:
		if not String(text).is_empty():
			messages.append(String(text))
	if not String(expansion.clue).is_empty():
		messages.append(String(expansion.clue))
	messages.append("Клиент ждёт около %d с." % roundi(expected))
	return {"expected_seconds": expected, "messages": messages}


func pickup(now: float) -> Dictionary:
	if active.is_empty():
		return {"messages": []}
	active.picked_at = now
	var messages: Array = []
	if (active.modifiers as Array).has(Mods.HOT_FOOD):
		var def: Dictionary = _mod_def(Mods.HOT_FOOD)
		active.fresh_window = Mods.fresh_window(def, float(active.order.get("distance", 0.0)))
		messages.append("Еда горячая ещё примерно %d с. Поторопитесь!" % roundi(float(active.fresh_window)))
	return {"messages": messages}


## Вызывать раз в 0.2–0.5 с. Возвращает события для HUD: [{kind, message}].
func update(now: float, courier_position: Vector3) -> Array:
	var events: Array = []
	var incident: Dictionary = Incidents.active_at(incidents, now)
	var incident_id: String = String(incident.get("id", ""))
	if incident_id != _announced_incident:
		if not incident_id.is_empty():
			events.append({"kind": "incident_started", "message": String(incident.announce), "incident": incident})
		elif not _announced_incident.is_empty():
			events.append({"kind": "incident_ended", "message": "Происшествие закончилось. Город снова в обычном режиме."})
		_announced_incident = incident_id
	if active.is_empty():
		return events
	var fresh: float = current_freshness(now)
	if fresh >= 0.0:
		var warned: Array = active.warned
		for threshold in _mod_def(Mods.HOT_FOOD).get("warnings", []):
			if fresh < float(threshold) and not warned.has(threshold):
				warned.append(threshold)
				events.append({"kind": "food_cooling", "message": "Еда остывает: %d%%" % roundi(fresh * 100.0)})
	if not bool(active.revealed):
		var dest: Vector3 = active.destination.position
		var radius: float = float(_mod_def(Mods.MYSTERY).get("reveal_radius", 45.0))
		if Vector2(courier_position.x - dest.x, courier_position.z - dest.z).length() <= radius:
			active.revealed = true
			events.append({"kind": "mystery_revealed", "message": "Нашли! Получатель — «%s»." % active.destination.name})
	return events


# --- Запросы для HUD / player.gd / navigation --------------------------------

func has_active_order() -> bool:
	return not active.is_empty()


func is_destination_visible() -> bool:
	return active.is_empty() or bool(active.revealed)


func current_destination() -> Dictionary:
	return active.get("destination", {})


func current_freshness(now: float) -> float:
	if active.is_empty() or not (active.modifiers as Array).has(Mods.HOT_FOOD) or float(active.picked_at) < 0.0:
		return -1.0
	return Mods.freshness(_mod_def(Mods.HOT_FOOD), float(active.fresh_window), now - float(active.picked_at))


## Для player.gd: множитель скорости пешком, бег, прыжок.
func movement_constraints() -> Dictionary:
	if active.is_empty() or float(active.picked_at) < 0.0:
		return {"walk_speed_multiplier": 1.0, "can_sprint": true, "can_jump": true}
	var e: Dictionary = active.effects
	return {"walk_speed_multiplier": float(e.walk_speed_multiplier), "can_sprint": bool(e.can_sprint), "can_jump": bool(e.can_jump)}


func can_use_vehicle(vehicle: String) -> bool:
	if active.is_empty() or float(active.picked_at) < 0.0:
		return true
	return (active.effects.allowed_vehicles as Array).has(vehicle)


## Для vehicle_controller.gd: множитель максимальной скорости от происшествий.
func vehicle_speed_multiplier(now: float, vehicle: String) -> float:
	var district_id: String = String(current_destination().get("district_id", ""))
	return float(Incidents.effects_at(config, incidents, now, district_id, vehicle).vehicle_speed_multiplier)


func contracts_lines() -> Array:
	return contracts.map(func(c): return Contracts.progress_text(c))


# --- Доставка ----------------------------------------------------------------

## ctx: base_reward:int и base_xp:int — то, что игра уже начисляет за заказ;
## quality:int (0..100, -1 если не хрупкий); vehicle:String;
## chain_candidates:Array[{id, name, position, district_id, district_name}].
## Итог: extra_money / extra_xp — сколько добавить к штатной награде.
## Если есть continue_to — заказ не закрывать, а вести курьера к новой точке.
func deliver(now: float, ctx: Dictionary) -> Dictionary:
	if active.is_empty():
		return {}
	var mods: Array = active.modifiers
	var effects: Dictionary = active.effects
	var customer: Dictionary = active.customer
	var dest: Dictionary = active.destination
	var vehicle: String = String(ctx.get("vehicle", "walking"))
	var first_leg: bool = int(active.chain_index) == 0
	var game_reward: int = int(ctx.get("base_reward", 0)) if first_leg else 0
	var leg_reward: int = game_reward if first_leg else int(active.leg_reward)
	var mod_mult: float = float(effects.reward_multiplier) if first_leg else 1.0

	var fresh: float = current_freshness(now)
	var elapsed: float = now - float(active.leg_started_at)
	var stars: int = Customers.rate(config, customer, elapsed, float(active.expected), int(ctx.get("quality", -1)), fresh, float(effects.time_tolerance_multiplier))
	var streak_result: Dictionary = Progression.apply_streak(config, streak, stars)
	streak = int(streak_result.streak)
	best_streak = maxi(best_streak, streak)

	var district_id: String = String(dest.district_id)
	var rep_before: int = int(district_reputation.get(district_id, 0))
	var tier_before: Dictionary = Progression.tier_info(config, rep_before)
	var incident: Dictionary = Incidents.effects_at(config, incidents, now, district_id, vehicle)
	var fresh_factor: float = 1.0 if fresh < 0.0 else Mods.freshness_reward_factor(_mod_def(Mods.HOT_FOOD), fresh)

	var priced: float = float(leg_reward) * mod_mult
	var order_money: int = roundi(priced * fresh_factor * (1.0 + float(tier_before.reward_bonus)) * float(incident.reward_multiplier) * float(streak_result.multiplier))
	var tip_money: int = Customers.tip(customer, stars, roundi(priced), float(effects.tip_multiplier) * float(incident.tip_multiplier))

	var xp: int
	if first_leg:
		xp = int(ctx.get("base_xp", 0)) + int(effects.xp_bonus)
	else:
		xp = int(_mod_def(Mods.CHAIN).get("stop_xp", 20))
	if stars == 5:
		xp += 10

	if not district_id.is_empty():
		district_reputation[district_id] = Progression.reputation_after_stars(config, rep_before, stars)
	var tier_after: Dictionary = Progression.tier_info(config, int(district_reputation.get(district_id, 0)))
	rating_history = Progression.push_rating(config, rating_history, stars)

	var messages: Array = ["%s %s: «%s»" % [Customers.stars_text(stars), customer.name, Customers.reaction(config, stars)]]
	if tip_money > 0:
		messages.append("Чаевые +%d ₸" % tip_money)
	if bool(streak_result.broken):
		messages.append("Серия прервана.")
	elif streak >= 2:
		messages.append("Серия %d · оплата ×%.1f" % [streak, float(streak_result.multiplier)])
	if fresh_factor < 0.999:
		messages.append("Еда остыла до %d%%: оплата ×%.2f" % [roundi(fresh * 100.0), fresh_factor])
	if not String(incident.incident).is_empty() and float(incident.reward_multiplier) > 1.0:
		messages.append("%s: оплата ×%.2f" % [incident.incident, float(incident.reward_multiplier)])
	if int(tier_after.tier) > int(tier_before.tier):
		messages.append("Район «%s»: теперь вы «%s» (+%d%% к оплате)" % [dest.district_name, tier_after.name, roundi(float(tier_after.reward_bonus) * 100.0)])

	# Цепочка: следующая остановка
	var continue_to: Dictionary = {}
	var chain_completed := false
	if mods.has(Mods.CHAIN):
		var def: Dictionary = _mod_def(Mods.CHAIN)
		var next_index: int = int(active.chain_index) + 1
		var r := _rng("chain:%s:%d" % [str(active.order.get("id", "")), next_index])
		if next_index <= int(def.get("extra_stops", 2)):
			continue_to = Mods.pick_chain_stop(def, dest.position, ctx.get("chain_candidates", []), active.visited, r)
		if continue_to.is_empty():
			chain_completed = int(active.chain_index) >= 1
		else:
			var stop_pos: Vector3 = _vec(continue_to.get("position", Vector3.ZERO))
			var hop: float = (dest.position as Vector3).distance_to(stop_pos)
			continue_to = continue_to.duplicate()
			continue_to.position = stop_pos
			continue_to["distance"] = hop
			continue_to["reward_preview"] = Mods.chain_stop_reward(def, hop, next_index)
			var next_customer: Dictionary = Customers.generate(config, r)
			continue_to["customer"] = next_customer
			messages.append("Остановка %d из %d: %s, %d м. Клиент: %s." % [next_index + 1, int(def.get("extra_stops", 2)) + 1, continue_to.get("name", ""), roundi(hop), next_customer.name])

	var completed: Array = Contracts.advance(contracts, {
		"stars": stars,
		"modifiers": mods if first_leg else [Mods.CHAIN],
		"streak": streak,
		"district_id": district_id,
		"tip": tip_money,
		"chain_completed": chain_completed,
	})
	var contract_money := 0
	var contract_xp := 0
	for c in completed:
		contract_money += int(c.reward_money)
		contract_xp += int(c.reward_xp)
		messages.append("Контракт выполнен: %s · +%d ₸ · +%d XP" % [c.title, int(c.reward_money), int(c.reward_xp)])

	var total_money: int = order_money + tip_money + contract_money
	var result := {
		"stars": stars,
		"customer": customer,
		"streak": streak,
		"streak_multiplier": float(streak_result.multiplier),
		"freshness": fresh,
		"order_money": order_money,
		"tip": tip_money,
		"contract_money": contract_money,
		"contract_xp": contract_xp,
		"contracts_completed": completed,
		"game_reward": game_reward,
		"total_money": total_money,
		"extra_money": total_money - game_reward,
		"xp": xp + contract_xp,
		"extra_xp": xp + contract_xp - (int(ctx.get("base_xp", 0)) if first_leg else 0),
		"district_reputation": int(district_reputation.get(district_id, 0)),
		"district_tier": tier_after,
		"chain_completed": chain_completed,
		"continue_to": continue_to,
		"messages": messages,
	}

	stats.deliveries = int(stats.deliveries) + 1
	stats.stars_total = int(stats.stars_total) + stars
	stats.tips = int(stats.tips) + tip_money
	stats.extra_money = int(stats.extra_money) + int(result.extra_money)
	stats.contract_money = int(stats.contract_money) + contract_money
	stats.contract_xp = int(stats.contract_xp) + contract_xp

	if continue_to.is_empty():
		active = {}
	else:
		var hop_distance: float = float(continue_to.distance)
		active.chain_index = int(active.chain_index) + 1
		active.leg_started_at = now
		active.leg_reward = int(continue_to.reward_preview)
		active.customer = continue_to.customer
		active.expected = Customers.expected_seconds(config, maxf(0.0, hop_distance - float(config.get("customers", {}).get("approach_allowance_meters", 60.0))), vehicle)
		active.destination = {
			"id": String(continue_to.get("id", "")),
			"name": String(continue_to.get("name", "")),
			"position": continue_to.position,
			"district_id": String(continue_to.get("district_id", "")),
			"district_name": String(continue_to.get("district_name", "")),
		}
		(active.visited as Array).append(active.destination.id)
	return result


## Отказ от заказа: серия и репутация района назначения падают.
func abandon(_now: float) -> Dictionary:
	return _fail("Заказ отменён. Серия прервана, клиент разочарован.")


## Просрочка экспресса или любой другой срыв по времени.
func expire(_now: float) -> Dictionary:
	return _fail("Заказ сорван по времени. Серия прервана, репутация района снижена.")


# --- Профиль -----------------------------------------------------------------

func export_profile() -> Dictionary:
	return {
		"version": PROFILE_VERSION,
		"district_reputation": district_reputation.duplicate(),
		"rating_history": rating_history.duplicate(),
		"best_streak_ever": maxi(best_streak_ever, best_streak),
	}


## Неверные значения отбрасываются: профиль мог быть повреждён или записан старой версией.
func import_profile(data: Dictionary) -> void:
	district_reputation = {}
	rating_history = []
	best_streak_ever = 0
	var max_points: int = int(config.get("reputation", {}).get("max_points", 100))
	var reps = data.get("district_reputation", {})
	if reps is Dictionary:
		for k in reps:
			if (reps[k] is int or reps[k] is float):
				district_reputation[String(k)] = clampi(int(reps[k]), 0, max_points)
	var history = data.get("rating_history", [])
	if history is Array:
		for s in history:
			if s is int or s is float:
				rating_history.append(clampi(int(s), 1, 5))
	var best = data.get("best_streak_ever", 0)
	if best is int or best is float:
		best_streak_ever = maxi(0, int(best))


# --- Внутреннее --------------------------------------------------------------

func _fail(message: String) -> Dictionary:
	if active.is_empty():
		return {"messages": []}
	var was_streak := streak
	streak = 0
	var district_id: String = String(active.destination.district_id)
	if not district_id.is_empty():
		district_reputation[district_id] = Progression.reputation_after_abandon(config, int(district_reputation.get(district_id, 0)))
	active = {}
	var messages: Array = [message]
	if was_streak >= 2:
		messages.append("Потеряна серия из %d доставок." % was_streak)
	return {"messages": messages, "streak_lost": was_streak}


func _mod_def(id: String) -> Dictionary:
	return config.get("modifiers", {}).get(id, {})


func _rng(salt: String) -> RandomNumberGenerator:
	var r := RandomNumberGenerator.new()
	r.seed = hash("%d:%s" % [shift_seed, salt])
	return r


static func _vec(value) -> Vector3:
	if value is Vector3:
		return value
	if value is Array and (value as Array).size() >= 3:
		return Vector3(float(value[0]), float(value[1]), float(value[2]))
	if value is Dictionary:
		return Vector3(float(value.get("x", 0.0)), float(value.get("y", 0.0)), float(value.get("z", 0.0)))
	return Vector3.ZERO
