extends RefCounted
## Серия доставок, репутация по районам и рейтинг курьера.


# --- Серия -------------------------------------------------------------------

## Возвращает новую серию и множитель для текущей доставки.
## 4-5★ растят серию, 3★ сохраняют, 1-2★ обнуляют.
static func apply_streak(config: Dictionary, streak: int, stars: int) -> Dictionary:
	var s: Dictionary = config.get("streak", {})
	var grow_at: int = int(s.get("min_stars_to_grow", 4))
	var break_at: int = int(s.get("max_stars_to_break", 2))
	var next := streak
	var broken := false
	if stars >= grow_at:
		next = streak + 1
	elif stars <= break_at:
		next = 0
		broken = streak > 0
	return {"streak": next, "multiplier": streak_multiplier(config, next), "broken": broken}


static func streak_multiplier(config: Dictionary, streak: int) -> float:
	var s: Dictionary = config.get("streak", {})
	var steps: int = clampi(streak - 1, 0, int(s.get("max_steps", 5)))
	return 1.0 + float(s.get("step", 0.1)) * float(steps)


# --- Репутация района --------------------------------------------------------

static func reputation_after_stars(config: Dictionary, points: int, stars: int) -> int:
	var r: Dictionary = config.get("reputation", {})
	var table: Dictionary = r.get("star_points", {})
	return clampi(points + int(table.get(str(stars), 0)), 0, int(r.get("max_points", 100)))


static func reputation_after_abandon(config: Dictionary, points: int) -> int:
	var r: Dictionary = config.get("reputation", {})
	return clampi(points + int(r.get("abandon_points", -5)), 0, int(r.get("max_points", 100)))


## {tier, name, reward_bonus, next_name, next_at}
static func tier_info(config: Dictionary, points: int) -> Dictionary:
	var tiers: Array = config.get("reputation", {}).get("tiers", [])
	var info := {"tier": 0, "name": "", "reward_bonus": 0.0, "next_name": "", "next_at": -1}
	for i in tiers.size():
		var t: Dictionary = tiers[i]
		if points >= int(t.get("min_points", 0)):
			info.tier = i
			info.name = String(t.get("name", ""))
			info.reward_bonus = float(t.get("reward_bonus", 0.0))
		elif info.next_at < 0:
			info.next_name = String(t.get("name", ""))
			info.next_at = int(t.get("min_points", 0))
	return info


# --- Рейтинг курьера ---------------------------------------------------------

static func push_rating(config: Dictionary, history: Array, stars: int) -> Array:
	var window: int = int(config.get("reputation", {}).get("rating_window", 20))
	var next: Array = history.duplicate()
	next.append(clampi(stars, 1, 5))
	while next.size() > window:
		next.pop_front()
	return next


## Средняя оценка; без оценок курьер считается пятизвёздочным.
static func average_rating(history: Array) -> float:
	if history.is_empty():
		return 5.0
	var total := 0.0
	for s in history:
		total += float(s)
	return total / float(history.size())
