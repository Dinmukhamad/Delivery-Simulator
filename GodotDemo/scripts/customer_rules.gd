extends RefCounted
## Клиенты: имя, характер, ожидаемое время, оценка в звёздах и чаевые.


static func generate(config: Dictionary, rng: RandomNumberGenerator) -> Dictionary:
	var c: Dictionary = config.get("customers", {})
	var names: Array = c.get("names", ["Клиент"])
	var moods: Dictionary = c.get("moods", {})
	var mood_id: String = _weighted_pick(moods, rng)
	var mood: Dictionary = moods.get(mood_id, {})
	return {
		"name": String(names[rng.randi_range(0, names.size() - 1)]) if not names.is_empty() else "Клиент",
		"mood": mood_id,
		"mood_name": String(mood.get("name", "")),
		"request": String(mood.get("request", "")),
		"time_tolerance": float(mood.get("time_tolerance", 1.0)),
		"tip_rate": float(mood.get("tip_rate", 0.0)),
		"quality_strict": int(mood.get("quality_strict", 0)),
	}


## Сколько секунд клиент считает нормой: от принятия заказа до вручения.
## Скорость берётся по рекомендованному транспорту заказа, поэтому выбор транспорта важен.
static func expected_seconds(config: Dictionary, distance: float, suggested_vehicle: String, time_multiplier: float = 1.0) -> float:
	var c: Dictionary = config.get("customers", {})
	var speeds: Dictionary = c.get("reference_speeds", {})
	var speed: float = maxf(0.5, float(speeds.get(suggested_vehicle, speeds.get("walking", 4.5))))
	var travel: float = (distance + float(c.get("approach_allowance_meters", 60.0))) / speed
	var seconds: float = (travel + float(c.get("handling_seconds", 20.0))) * time_multiplier
	return maxf(float(c.get("min_expected_seconds", 40.0)), seconds)


## Оценка 1..5.
## quality: 0..100 для хрупкого груза, -1 если не применимо.
## fresh: 0..1 для горячей еды, -1 если не применимо.
static func rate(config: Dictionary, customer: Dictionary, elapsed: float, expected: float, quality: int = -1, fresh: float = -1.0, tolerance_multiplier: float = 1.0) -> int:
	var c: Dictionary = config.get("customers", {})
	var thresholds: Array = c.get("star_thresholds", [0.8, 1.0, 1.3, 1.7])
	var patience: float = maxf(1.0, expected * float(customer.get("time_tolerance", 1.0)) * tolerance_multiplier)
	var ratio: float = elapsed / patience
	var stars := 1
	for i in thresholds.size():
		if ratio <= float(thresholds[i]):
			stars = 5 - i
			break
	if quality >= 0:
		if quality < 40:
			stars -= 2
		elif quality < 70:
			stars -= 1
		var strict: int = int(customer.get("quality_strict", 0))
		if strict > 0 and quality < strict:
			stars -= 1
	if fresh >= 0.0:
		if fresh < 0.2:
			stars -= 2
		elif fresh < 0.5:
			stars -= 1
	return clampi(stars, 1, 5)


## Чаевые только за 4★ (x1) и 5★ (x2).
static func tip(customer: Dictionary, stars: int, reward: int, tip_multiplier: float = 1.0) -> int:
	if stars < 4:
		return 0
	var factor: float = 2.0 if stars >= 5 else 1.0
	return maxi(0, roundi(float(reward) * float(customer.get("tip_rate", 0.0)) * factor * tip_multiplier))


static func reaction(config: Dictionary, stars: int) -> String:
	var reactions: Dictionary = config.get("customers", {}).get("reactions", {})
	return String(reactions.get(str(stars), ""))


static func stars_text(stars: int) -> String:
	return "★".repeat(clampi(stars, 0, 5)) + "☆".repeat(5 - clampi(stars, 0, 5))


static func _weighted_pick(table: Dictionary, rng: RandomNumberGenerator) -> String:
	var keys: Array = table.keys()
	keys.sort()
	var total := 0.0
	for k in keys:
		total += maxf(0.0, float((table[k] as Dictionary).get("weight", 1.0)))
	if keys.is_empty() or total <= 0.0:
		return "regular"
	var roll: float = rng.randf() * total
	for k in keys:
		roll -= maxf(0.0, float((table[k] as Dictionary).get("weight", 1.0)))
		if roll < 0.0:
			return String(k)
	return String(keys[keys.size() - 1])
