extends RefCounted
## Городские происшествия во время смены: ливень, ремонт дорог, час пик.
## Расписание строится заранее по seed смены, поэтому одинаково у Host и клиентов.


## districts: Array[Dictionary] с ключами id, name
static func build_schedule(config: Dictionary, shift_seconds: float, rng: RandomNumberGenerator, districts: Array) -> Array:
	var c: Dictionary = config.get("incidents", {})
	var types: Dictionary = c.get("types", {})
	var horizon: float = shift_seconds if shift_seconds > 0.0 else float(c.get("unlimited_horizon_seconds", 3600))
	var schedule: Array = []
	var t: float = float(c.get("first_start_seconds", 150))
	var last_type := ""
	while not types.is_empty():
		var type_id: String = _weighted_pick(types, rng, last_type)
		var def: Dictionary = types[type_id]
		var duration: float = float(def.get("duration_seconds", 120))
		if t + duration > horizon:
			break
		var incident := {
			"id": "%s:%d" % [type_id, int(t)],
			"type": type_id,
			"name": String(def.get("name", type_id)),
			"start": t,
			"end": t + duration,
			"scope": String(def.get("scope", "city")),
			"district_id": "",
			"district_name": "",
		}
		if incident.scope == "district" and not districts.is_empty():
			var d: Dictionary = districts[rng.randi_range(0, districts.size() - 1)]
			incident.district_id = String(d.get("id", ""))
			incident.district_name = String(d.get("name", ""))
		var announce: String = String(def.get("announce", ""))
		incident["announce"] = announce % [incident.district_name] if incident.scope == "district" else announce
		schedule.append(incident)
		last_type = type_id
		t += duration + rng.randf_range(float(c.get("gap_min_seconds", 180)), float(c.get("gap_max_seconds", 260)))
	return schedule


static func active_at(schedule: Array, t: float) -> Dictionary:
	for item in schedule:
		var incident: Dictionary = item
		if t >= float(incident.start) and t < float(incident.end):
			return incident
	return {}


## Эффекты для конкретной доставки: район назначения и транспорт курьера.
static func effects_at(config: Dictionary, schedule: Array, t: float, district_id: String, vehicle: String) -> Dictionary:
	var effects := {"incident": "", "vehicle_speed_multiplier": 1.0, "expected_time_multiplier": 1.0, "tip_multiplier": 1.0, "reward_multiplier": 1.0}
	var incident: Dictionary = active_at(schedule, t)
	if incident.is_empty():
		return effects
	if incident.scope == "district" and incident.district_id != district_id:
		return effects
	var def: Dictionary = config.get("incidents", {}).get("types", {}).get(incident.type, {})
	var speeds: Dictionary = def.get("vehicle_speed_multiplier", {})
	effects.incident = String(incident.name)
	effects.vehicle_speed_multiplier = float(speeds.get(vehicle, 1.0))
	effects.expected_time_multiplier = float(def.get("expected_time_multiplier", 1.0))
	effects.tip_multiplier = float(def.get("tip_multiplier", 1.0))
	effects.reward_multiplier = float(def.get("reward_multiplier", 1.0))
	return effects


## Один тип не повторяется два раза подряд, если есть из чего выбрать.
static func _weighted_pick(types: Dictionary, rng: RandomNumberGenerator, avoid: String) -> String:
	var keys: Array = types.keys()
	keys.sort()
	if keys.size() > 1 and keys.has(avoid):
		keys.erase(avoid)
	var total := 0.0
	for k in keys:
		total += maxf(0.0, float((types[k] as Dictionary).get("weight", 1.0)))
	var roll: float = rng.randf() * total
	for k in keys:
		roll -= maxf(0.0, float((types[k] as Dictionary).get("weight", 1.0)))
		if roll < 0.0:
			return String(k)
	return String(keys[keys.size() - 1])
