extends RefCounted
## Контракты смены: 3 цели на смену с наградой за выполнение.


static func pick_for_shift(config: Dictionary, level: int, rng: RandomNumberGenerator) -> Array:
	var c: Dictionary = config.get("contracts", {})
	var count: int = int(c.get("per_shift", 3))
	var pool: Array = []
	for item in c.get("pool", []):
		var def: Dictionary = item
		if level >= int(def.get("required_level", 1)):
			pool.append(def)
	for i in range(pool.size() - 1, 0, -1):
		var j: int = rng.randi_range(0, i)
		var tmp = pool[i]
		pool[i] = pool[j]
		pool[j] = tmp
	var picked: Array = []
	for def in pool.slice(0, count):
		var state: Dictionary = (def as Dictionary).duplicate(true)
		state["progress"] = 0
		state["done"] = false
		state["seen"] = []
		picked.append(state)
	return picked


## Продвигает контракты по событию доставки. Возвращает только что выполненные.
## event: stars:int, modifiers:Array, streak:int, district_id:String, tip:int, chain_completed:bool
static func advance(contracts: Array, event: Dictionary) -> Array:
	var completed: Array = []
	var stars: int = int(event.get("stars", 0))
	var mods: Array = event.get("modifiers", [])
	for item in contracts:
		var c: Dictionary = item
		if c.get("done", false):
			continue
		match String(c.get("metric", "")):
			"hot_good":
				if mods.has("hot_food") and stars >= 4:
					c.progress = int(c.progress) + 1
			"streak":
				c.progress = maxi(int(c.progress), int(event.get("streak", 0)))
			"districts":
				var district: String = String(event.get("district_id", ""))
				var seen: Array = c.get("seen", [])
				if not district.is_empty() and not seen.has(district):
					seen.append(district)
				c.seen = seen
				c.progress = seen.size()
			"five_stars":
				if stars == 5:
					c.progress = int(c.progress) + 1
			"mystery":
				if mods.has("mystery"):
					c.progress = int(c.progress) + 1
			"tips_money":
				c.progress = int(c.progress) + int(event.get("tip", 0))
			"chain_complete":
				if event.get("chain_completed", false):
					c.progress = int(c.progress) + 1
			"vip_five":
				if mods.has("vip") and stars == 5:
					c.progress = int(c.progress) + 1
		if int(c.progress) >= int(c.get("target", 1)):
			c.progress = int(c.get("target", 1))
			c.done = true
			completed.append(c)
	return completed


## Строка для HUD: «• Весь город — 2 / 4».
static func progress_text(contract: Dictionary) -> String:
	var mark: String = "✓" if contract.get("done", false) else "•"
	return "%s %s — %d / %d" % [mark, String(contract.get("title", "")), int(contract.get("progress", 0)), int(contract.get("target", 1))]
