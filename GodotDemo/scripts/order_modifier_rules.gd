extends RefCounted
## Модификаторы заказа. Чистые функции без состояния: Host может считать их
## для любого курьера, а одинаковый seed даёт одинаковый результат в LAN.

const HOT_FOOD := "hot_food"
const HEAVY := "heavy"
const VIP := "vip"
const CHAIN := "chain"
const MYSTERY := "mystery"

const ALL_VEHICLES := ["walking", "bicycle", "scooter", "car", "airplane"]


## Выбирает модификаторы для заказа.
## context: level:int, district_tier:int, rating:float, rating_votes:int
static func roll(config: Dictionary, order: Dictionary, context: Dictionary, rng: RandomNumberGenerator) -> Array:
	var defs: Dictionary = config.get("modifiers", {})
	var max_count: int = int(config.get("max_modifiers_per_order", 1))
	var ids: Array = defs.keys()
	ids.sort()
	_shuffle(ids, rng)
	var picked: Array = []
	for id in ids:
		if picked.size() >= max_count:
			break
		var def: Dictionary = defs[id]
		if not is_eligible(String(id), def, order, context):
			continue
		if rng.randf() < float(def.get("chance", 0.0)):
			picked.append(String(id))
	return picked


static func is_eligible(id: String, def: Dictionary, order: Dictionary, context: Dictionary) -> bool:
	if int(context.get("level", 1)) < int(def.get("required_level", 1)):
		return false
	var excluded: Array = def.get("excluded_order_types", [])
	if excluded.has(String(order.get("type", "standard"))):
		return false
	match id:
		VIP:
			if int(context.get("district_tier", 0)) < int(def.get("min_district_tier", 0)):
				return false
			var votes: int = int(context.get("rating_votes", 0))
			if votes >= int(def.get("min_rating_votes", 0)) and float(context.get("rating", 5.0)) < float(def.get("min_rating", 0.0)):
				return false
		MYSTERY:
			if float(order.get("distance", 0.0)) < float(def.get("min_distance", 0.0)):
				return false
	return true


## Сводит эффекты выбранных модификаторов в один словарь.
static func combined_effects(config: Dictionary, ids: Array) -> Dictionary:
	var defs: Dictionary = config.get("modifiers", {})
	var effects := {
		"reward_multiplier": 1.0,
		"xp_bonus": 0,
		"walk_speed_multiplier": 1.0,
		"can_sprint": true,
		"can_jump": true,
		"allowed_vehicles": ALL_VEHICLES.duplicate(),
		"tip_multiplier": 1.0,
		"time_tolerance_multiplier": 1.0,
		"hides_destination": false,
		"tags": [],
		"descriptions": [],
	}
	for id in ids:
		var def: Dictionary = defs.get(id, {})
		effects.reward_multiplier = float(effects.reward_multiplier) * float(def.get("reward_multiplier", 1.0))
		effects.xp_bonus = int(effects.xp_bonus) + int(def.get("xp_bonus", 0))
		effects.tip_multiplier = float(effects.tip_multiplier) * float(def.get("tip_multiplier", 1.0))
		effects.time_tolerance_multiplier = float(effects.time_tolerance_multiplier) * float(def.get("time_tolerance_multiplier", 1.0))
		(effects.tags as Array).append(String(def.get("tag", id)))
		(effects.descriptions as Array).append(String(def.get("description", "")))
		if id == HEAVY:
			effects.walk_speed_multiplier = minf(float(effects.walk_speed_multiplier), float(def.get("walk_speed_multiplier", 1.0)))
			effects.can_sprint = false
			effects.can_jump = false
			var allowed: Array = def.get("allowed_vehicles", ALL_VEHICLES)
			effects.allowed_vehicles = (effects.allowed_vehicles as Array).filter(func(v): return allowed.has(v))
		if id == MYSTERY:
			effects.hides_destination = true
	return effects


# --- Горячая еда -------------------------------------------------------------

## Сколько секунд после получения еда остаётся полностью горячей.
static func fresh_window(def: Dictionary, distance: float) -> float:
	return maxf(float(def.get("fresh_min_seconds", 45.0)), distance / 100.0 * float(def.get("fresh_seconds_per_100m", 35.0)))


## Свежесть 0..1: 1 внутри окна, затем линейно остывает.
static func freshness(def: Dictionary, window: float, seconds_since_pickup: float) -> float:
	if seconds_since_pickup <= window:
		return 1.0
	var cooling: float = maxf(1.0, window * float(def.get("cooling_ratio", 1.0)))
	return clampf(1.0 - (seconds_since_pickup - window) / cooling, 0.0, 1.0)


static func freshness_reward_factor(def: Dictionary, fresh: float) -> float:
	return lerpf(float(def.get("min_reward_factor", 0.6)), 1.0, clampf(fresh, 0.0, 1.0))


# --- Адрес по подсказке ------------------------------------------------------

## Подсказка без точного названия: район, направление, расстояние и первая буква.
static func mystery_clue(order: Dictionary) -> String:
	var name: String = String(order.get("delivery_name", ""))
	var district: String = String(order.get("delivery_district", "город"))
	var parts: Array = ["Получатель где-то в районе «%s»." % district]
	var from = order.get("pickup_position", null)
	var to = order.get("delivery_position", null)
	if from is Vector3 and to is Vector3:
		var delta: Vector3 = (to as Vector3) - (from as Vector3)
		var meters: int = int(roundi(Vector2(delta.x, delta.z).length() / 10.0) * 10)
		parts.append("Примерно %d м %s от точки получения." % [meters, compass_word(delta)])
	if not name.is_empty():
		parts.append("Вывеска начинается на «%s»." % name.substr(0, 1))
	return " ".join(parts)


## Направление по сторонам света. Север = -Z (вперёд в Godot).
static func compass_word(delta: Vector3) -> String:
	var words := ["к северу", "к северо-востоку", "к востоку", "к юго-востоку", "к югу", "к юго-западу", "к западу", "к северо-западу"]
	var angle: float = atan2(delta.x, -delta.z)
	var index: int = posmod(roundi(angle / (PI / 4.0)), 8)
	return words[index]


# --- Цепочка -----------------------------------------------------------------

## Следующая остановка: ближайшие к последней точке, без повторов, в пределах max_hop.
## candidates: Array[Dictionary] с ключами id, name, position(Vector3), district_id, district_name
static func pick_chain_stop(def: Dictionary, from_position: Vector3, candidates: Array, visited_ids: Array, rng: RandomNumberGenerator) -> Dictionary:
	var max_hop: float = float(def.get("max_hop_meters", 160.0))
	var options: Array = []
	for c in candidates:
		var candidate: Dictionary = c
		if visited_ids.has(candidate.get("id", "")):
			continue
		var pos = candidate.get("position", null)
		if not (pos is Vector3):
			continue
		var d: float = from_position.distance_to(pos)
		if d >= 8.0 and d <= max_hop:
			options.append(candidate)
	if options.is_empty():
		return {}
	return options[rng.randi_range(0, options.size() - 1)]


static func chain_stop_reward(def: Dictionary, hop_distance: float, stop_index: int) -> int:
	var base: float = float(def.get("stop_base_reward", 90)) + hop_distance * float(def.get("stop_distance_reward", 2.5))
	return roundi(base * (1.0 + float(def.get("stop_growth", 0.25)) * float(stop_index)))


static func _shuffle(items: Array, rng: RandomNumberGenerator) -> void:
	for i in range(items.size() - 1, 0, -1):
		var j: int = rng.randi_range(0, i)
		var tmp = items[i]
		items[i] = items[j]
		items[j] = tmp
