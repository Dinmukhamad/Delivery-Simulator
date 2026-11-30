extends SceneTree
## Запуск: godot --headless --path GodotDemo --script tests/gameplay_expansion.gd -- --test-mode
## Код выхода 0 — все проверки прошли.

const Mods := preload("res://scripts/order_modifier_rules.gd")
const Customers := preload("res://scripts/customer_rules.gd")
const Progression := preload("res://scripts/progression_rules.gd")
const Contracts := preload("res://scripts/contract_rules.gd")
const Incidents := preload("res://scripts/city_incident_rules.gd")
const Director := preload("res://scripts/shift_director.gd")
const City := preload("res://tests/gameplay_expansion_city.gd")

var _passed := 0
var _failed: Array = []
var config: Dictionary


func _init() -> void:
	config = Director.load_config()
	_run("config", _test_config)
	_run("modifiers_deterministic", _test_modifiers_deterministic)
	_run("modifiers_level_gate", _test_modifiers_level_gate)
	_run("vip_needs_reputation", _test_vip_needs_reputation)
	_run("hot_food_freshness", _test_hot_food_freshness)
	_run("heavy_effects", _test_heavy_effects)
	_run("customer_rating", _test_customer_rating)
	_run("customer_tip", _test_customer_tip)
	_run("streak", _test_streak)
	_run("reputation", _test_reputation)
	_run("contracts", _test_contracts)
	_run("incidents", _test_incidents)
	_run("director_flow", _test_director_flow)
	_run("director_failures", _test_director_failures)
	_run("director_chain", _test_director_chain)
	_run("director_mystery", _test_director_mystery)
	_run("director_hot_food", _test_director_hot_food)
	_run("profile_sanitize", _test_profile_sanitize)
	print("")
	for f in _failed:
		printerr("FAIL: ", f)
	print("GAMEPLAY_EXPANSION_TESTS: %d checks, %d failures" % [_passed + _failed.size(), _failed.size()])
	quit(0 if _failed.is_empty() else 1)


func _run(name: String, test: Callable) -> void:
	var before := _failed.size()
	test.call()
	print("%s %s" % ["ok  " if _failed.size() == before else "FAIL", name])


func check(condition: bool, message: String) -> void:
	if condition:
		_passed += 1
	else:
		_failed.append(message)


func _rng(seed_value: int) -> RandomNumberGenerator:
	var r := RandomNumberGenerator.new()
	r.seed = seed_value
	return r


## Конфиг, где выпадает только один модификатор и всегда.
func _only(id: String) -> Dictionary:
	var cfg: Dictionary = config.duplicate(true)
	for k in cfg.modifiers:
		cfg.modifiers[k].chance = 1.0 if k == id else 0.0
	return cfg


# --- Тесты -------------------------------------------------------------------

func _test_config() -> void:
	check(not config.is_empty(), "config loads")
	check((config.get("modifiers", {}) as Dictionary).size() == 5, "five modifiers")
	check((config.contracts.pool as Array).size() >= 6, "contract pool")


func _test_modifiers_deterministic() -> void:
	var order := City.make_order(1, 0, 4)
	var ctx := {"level": 10, "district_tier": 3, "rating": 5.0, "rating_votes": 10}
	var a: Array = Mods.roll(config, order, ctx, _rng(42))
	var b: Array = Mods.roll(config, order, ctx, _rng(42))
	check(a == b, "same seed gives same modifiers")
	check(a.size() <= int(config.max_modifiers_per_order), "respects max modifiers")


func _test_modifiers_level_gate() -> void:
	var r := _rng(7)
	var seen := {}
	for i in 400:
		var order := City.make_order(i, i, i + 3)
		for id in Mods.roll(config, order, {"level": 1, "district_tier": 3}, r):
			seen[id] = true
	check(seen.has("hot_food"), "hot food appears at level 1")
	check(not seen.has("heavy") and not seen.has("vip") and not seen.has("chain") and not seen.has("mystery"), "level 1 gets only hot food, got %s" % [seen.keys()])


func _test_vip_needs_reputation() -> void:
	var cfg := _only("vip")
	var order := City.make_order(1, 0, 4)
	check(Mods.roll(cfg, order, {"level": 10, "district_tier": 1}, _rng(1)).is_empty(), "vip hidden at tier 1")
	check(Mods.roll(cfg, order, {"level": 10, "district_tier": 2}, _rng(1)) == ["vip"], "vip shown at tier 2")
	check(Mods.roll(cfg, order, {"level": 10, "district_tier": 2, "rating": 3.9, "rating_votes": 5}, _rng(1)).is_empty(), "vip hidden for low rating")
	var express := City.make_order(2, 0, 4, "express")
	check(Mods.roll(_only("chain"), express, {"level": 10}, _rng(1)).is_empty(), "chain excluded from express")


func _test_hot_food_freshness() -> void:
	var def: Dictionary = config.modifiers.hot_food
	var window := Mods.fresh_window(def, 300.0)
	check(is_equal_approx(window, 105.0), "window 300 m = 105 s, got %s" % window)
	check(is_equal_approx(Mods.fresh_window(def, 50.0), 50.0), "minimum window")
	check(Mods.freshness(def, window, 100.0) == 1.0, "fresh inside window")
	check(is_equal_approx(Mods.freshness(def, window, 157.5), 0.5), "half cooled")
	check(Mods.freshness(def, window, 1000.0) == 0.0, "fully cold")
	check(is_equal_approx(Mods.freshness_reward_factor(def, 0.0), 0.6), "cold pays 60%")


func _test_heavy_effects() -> void:
	var e := Mods.combined_effects(config, ["heavy"])
	check(not e.can_sprint and not e.can_jump, "heavy blocks sprint and jump")
	check(is_equal_approx(e.walk_speed_multiplier, 0.6), "heavy slows walking")
	check(not (e.allowed_vehicles as Array).has("bicycle"), "heavy forbids bicycle")
	check((e.allowed_vehicles as Array).has("car"), "heavy allows car")
	check(is_equal_approx(e.reward_multiplier, float(config.modifiers.heavy.reward_multiplier)) and float(e.reward_multiplier) > 1.0, "heavy pays more")


func _test_customer_rating() -> void:
	var regular := {"time_tolerance": 1.0, "tip_rate": 0.1, "quality_strict": 0}
	var picky := {"time_tolerance": 1.0, "tip_rate": 0.1, "quality_strict": 90}
	var patient := {"time_tolerance": 1.4, "tip_rate": 0.1, "quality_strict": 0}
	check(Customers.rate(config, regular, 50.0, 100.0) == 5, "fast = 5")
	check(Customers.rate(config, regular, 95.0, 100.0) == 4, "on time = 4")
	check(Customers.rate(config, regular, 120.0, 100.0) == 3, "a bit late = 3")
	check(Customers.rate(config, regular, 250.0, 100.0) == 1, "very late = 1")
	check(Customers.rate(config, patient, 120.0, 100.0) == 4, "patient forgives")
	check(Customers.rate(config, regular, 50.0, 100.0, 30) == 3, "broken parcel -2")
	check(Customers.rate(config, picky, 50.0, 100.0, 85) == 4, "picky -1 under 90 percent")
	check(Customers.rate(config, picky, 50.0, 100.0, 65) == 3, "picky + damaged = -2")
	check(Customers.rate(config, regular, 50.0, 100.0, -1, 0.1) == 3, "cold food -2")
	var walk := Customers.expected_seconds(config, 100.0, "walking")
	var car := Customers.expected_seconds(config, 100.0, "car")
	check(walk > car, "expectation depends on suggested vehicle")
	check(Customers.expected_seconds(config, 0.0, "car") >= 40.0, "minimum expectation")
	var a := Customers.generate(config, _rng(5))
	var b := Customers.generate(config, _rng(5))
	check(a == b and not String(a.name).is_empty(), "customer deterministic")


func _test_customer_tip() -> void:
	var c := {"tip_rate": 0.1}
	check(Customers.tip(c, 3, 500) == 0, "no tip for 3")
	check(Customers.tip(c, 4, 500) == 50, "tip for 4")
	check(Customers.tip(c, 5, 500) == 100, "double tip for 5")
	check(Customers.tip(c, 5, 500, 3.0) == 300, "vip tip multiplier")
	check(Customers.stars_text(4) == "★★★★☆", "stars text")


func _test_streak() -> void:
	var s := Progression.apply_streak(config, 0, 5)
	check(s.streak == 1 and is_equal_approx(s.multiplier, 1.0), "first good delivery x1.0")
	var step: float = float(config.streak.step)
	var cap: float = 1.0 + step * float(config.streak.max_steps)
	s = Progression.apply_streak(config, 3, 4)
	check(s.streak == 4 and is_equal_approx(s.multiplier, 1.0 + step * 3.0), "fourth = 1 + 3 steps")
	s = Progression.apply_streak(config, 4, 3)
	check(s.streak == 4 and not s.broken, "3 stars keeps streak")
	s = Progression.apply_streak(config, 4, 2)
	check(s.streak == 0 and s.broken, "2 stars breaks streak")
	check(is_equal_approx(Progression.streak_multiplier(config, 50), cap), "multiplier cap")


func _test_reputation() -> void:
	check(Progression.tier_info(config, 0).tier == 0, "tier 0")
	check(Progression.tier_info(config, 24).next_at == 25, "next tier threshold")
	check(Progression.tier_info(config, 25).tier == 1, "tier 1 at 25")
	check(Progression.tier_info(config, 100).tier == 3, "top tier")
	check(Progression.reputation_after_stars(config, 98, 5) == 100, "clamp top")
	check(Progression.reputation_after_stars(config, 2, 1) == 0, "clamp bottom")
	check(Progression.reputation_after_abandon(config, 10) == 5, "abandon -5")
	var h: Array = []
	for i in 25:
		h = Progression.push_rating(config, h, 5 if i < 20 else 1)
	check(h.size() == 20, "rating window")
	check(is_equal_approx(Progression.average_rating(h), 4.0), "rating average, got %s" % Progression.average_rating(h))
	check(Progression.average_rating([]) == 5.0, "new courier rating")


func _test_contracts() -> void:
	var picked := Contracts.pick_for_shift(config, 1, _rng(3))
	check(picked.size() == 3, "three contracts")
	for c in picked:
		check(int(c.required_level) <= 1, "level filter %s" % c.id)
	var whole_city := [{"id": "whole_city", "title": "Весь город", "metric": "districts", "target": 3, "progress": 0, "done": false, "seen": [], "reward_money": 700, "reward_xp": 70}]
	Contracts.advance(whole_city, {"district_id": "a"})
	Contracts.advance(whole_city, {"district_id": "a"})
	check(whole_city[0].progress == 1, "same district counted once")
	Contracts.advance(whole_city, {"district_id": "b"})
	var done := Contracts.advance(whole_city, {"district_id": "c"})
	check(done.size() == 1 and whole_city[0].done, "districts contract completes")
	check(Contracts.advance(whole_city, {"district_id": "d"}).is_empty(), "done contract not repeated")


func _test_incidents() -> void:
	var a := Incidents.build_schedule(config, 900.0, _rng(9), City.DISTRICTS)
	var b := Incidents.build_schedule(config, 900.0, _rng(9), City.DISTRICTS)
	check(a == b, "schedule deterministic")
	check(a.size() >= 2, "at least two incidents in 15 minutes, got %d" % a.size())
	var last_end := 0.0
	var last_type := ""
	for inc in a:
		check(float(inc.start) >= last_end, "incidents do not overlap")
		check(float(inc.end) <= 900.0, "incident inside shift")
		check(inc.type != last_type, "no same incident twice in a row")
		if inc.scope == "district":
			check(not String(inc.district_id).is_empty(), "district incident has district")
		last_end = float(inc.end)
		last_type = inc.type
	var rain := [{"id": "rain:0", "type": "rain", "name": "Ливень", "start": 0.0, "end": 100.0, "scope": "city", "district_id": ""}]
	var e := Incidents.effects_at(config, rain, 50.0, "business", "bicycle")
	check(is_equal_approx(e.vehicle_speed_multiplier, 0.85) and is_equal_approx(e.tip_multiplier, 1.5), "rain effects")
	check(Incidents.effects_at(config, rain, 150.0, "business", "bicycle").incident == "", "rain over")
	var works := [{"id": "w", "type": "road_works", "name": "Ремонт дорог", "start": 0.0, "end": 100.0, "scope": "district", "district_id": "park"}]
	check(is_equal_approx(Incidents.effects_at(config, works, 10.0, "park", "car").reward_multiplier, 1.25), "road works bonus in district")
	check(Incidents.effects_at(config, works, 10.0, "business", "car").incident == "", "road works only in its district")


func _test_director_flow() -> void:
	var d := Director.new()
	var start := d.start_shift(_only("vip"), {}, 5, 1234, 900.0, City.DISTRICTS)
	check((start.contracts as Array).size() == 3, "director picks contracts")
	var order := City.make_order(1, 0, 0)
	var shown := d.decorate_order(order)
	check(shown.has("expansion") and order.get("expansion") == null, "decorate does not mutate source order")
	check((shown.expansion.modifiers as Array).is_empty(), "no vip without reputation")
	d.accept(shown, 0.0, "walking")
	d.pickup(10.0)
	var r := d.deliver(20.0, {"base_reward": int(order.reward), "base_xp": 50, "vehicle": "walking"})
	check(r.stars == 5, "fast delivery = 5 stars")
	check(r.game_reward == int(order.reward), "game reward passed through")
	check(r.extra_money == r.total_money - r.game_reward, "extra money consistent")
	check(r.extra_money >= int(r.tip), "tip included in extra")
	check(r.xp == 60 + int(r.contract_xp), "xp = base 50 + 10 for five stars")
	check(not d.has_active_order(), "order closed")
	check(int(d.district_reputation.business) == 6, "reputation grows")
	# Набираем репутацию — VIP должен появиться
	d.district_reputation["business"] = 60
	var vip := d.decorate_order(City.make_order(2, 0, 0))
	check(vip.expansion.modifiers == ["vip"], "vip unlocked by reputation")
	check(int(vip.expansion.reward_preview) > int(vip.reward), "preview includes bonuses")


func _test_director_failures() -> void:
	var d := Director.new()
	d.start_shift(_only("none"), {}, 3, 5, 900.0, City.DISTRICTS)
	for i in 3:
		var o := City.make_order(i, 0, 0)
		d.accept(o, 0.0)
		d.pickup(1.0)
		d.deliver(2.0, {"base_reward": 300, "base_xp": 50})
	check(d.streak == 3, "streak of three")
	d.accept(City.make_order(9, 0, 0), 10.0)
	var fail := d.abandon(11.0)
	check(d.streak == 0 and int(fail.streak_lost) == 3, "abandon breaks streak")
	check(int(d.district_reputation.business) == 13, "abandon costs reputation (18 - 5)")
	d.accept(City.make_order(10, 0, 0), 20.0)
	var late := d.deliver(20.0 + 10000.0, {"base_reward": 300, "base_xp": 50})
	check(late.stars == 1 and late.tip == 0, "very late = 1 star, no tip")
	check(d.abandon(0.0).messages.is_empty(), "abandon without order is safe")


func _test_director_chain() -> void:
	var d := Director.new()
	d.start_shift(_only("chain"), {}, 3, 77, 900.0, City.DISTRICTS)
	var order := d.decorate_order(City.make_order(1, 2, 4))
	check(order.expansion.modifiers == ["chain"], "chain rolled")
	d.accept(order, 0.0)
	d.pickup(5.0)
	var ctx := {"base_reward": 400, "base_xp": 50, "vehicle": "scooter", "chain_candidates": City.chain_candidates()}
	var stops := 1
	var r := d.deliver(30.0, ctx)
	var visited := [String(order.delivery_id)]
	while not (r.continue_to as Dictionary).is_empty():
		var next: Dictionary = r.continue_to
		check(not visited.has(next.id), "chain does not repeat stops")
		visited.append(next.id)
		check(float(next.distance) <= 160.0, "chain hop within limit")
		check(d.current_destination().id == next.id, "destination moved to next stop")
		stops += 1
		r = d.deliver(30.0 + stops * 20.0, ctx)
		check(r.game_reward == 0 and r.extra_money == r.total_money, "chain stop is paid by expansion")
		check(stops <= 3, "no more than 1 + extra_stops")
		if stops > 3:
			break
	check(stops == 3, "chain has 3 stops in test city, got %d" % stops)
	check(r.chain_completed, "chain completed on last stop")
	check(not d.has_active_order(), "chain closes order")


func _test_director_mystery() -> void:
	var d := Director.new()
	d.start_shift(_only("mystery"), {}, 5, 11, 900.0, City.DISTRICTS)
	var order := d.decorate_order(City.make_order(1, 0, 4))
	check(order.expansion.modifiers == ["mystery"], "mystery rolled")
	check(String(order.expansion.clue).contains("Жилые кварталы") and not String(order.expansion.clue).contains("Жилой корпус 7"), "clue hides exact name")
	d.accept(order, 0.0)
	check(not d.is_destination_visible(), "marker hidden")
	var far := d.update(5.0, Vector3.ZERO)
	check(far.filter(func(e): return e.kind == "mystery_revealed").is_empty(), "not revealed far away")
	var near := d.update(6.0, (order.delivery_position as Vector3) + Vector3(20, 0, 20))
	check(near.filter(func(e): return e.kind == "mystery_revealed").size() == 1, "revealed nearby")
	check(d.is_destination_visible(), "marker visible after reveal")
	check(Mods.compass_word(Vector3(0, 0, -10)) == "к северу" and Mods.compass_word(Vector3(10, 0, 0)) == "к востоку", "compass")


func _test_director_hot_food() -> void:
	var d := Director.new()
	d.start_shift(_only("hot_food"), {}, 1, 3, 900.0, City.DISTRICTS)
	var order := d.decorate_order(City.make_order(1, 0, 1))
	check(order.expansion.modifiers == ["hot_food"], "hot food rolled")
	d.accept(order, 0.0)
	check(d.current_freshness(1.0) == -1.0, "no cooling before pickup")
	d.pickup(10.0)
	var window: float = float(d.active.fresh_window)
	var warnings := 0
	for t in range(10, 10 + int(window * 2.0) + 5, 5):
		for e in d.update(float(t), Vector3.ZERO):
			if e.kind == "food_cooling":
				warnings += 1
	check(warnings == 2, "two cooling warnings, got %d" % warnings)
	var cold := d.deliver(10.0 + window * 3.0, {"base_reward": 400, "base_xp": 50})
	check(cold.freshness == 0.0, "food is cold")
	check(int(cold.order_money) < 400, "cold food pays less than base, got %d" % cold.order_money)


func _test_profile_sanitize() -> void:
	var d := Director.new()
	d.start_shift(config, {"district_reputation": {"park": 500, "x": "bad"}, "rating_history": [5, 9, "x", 0], "best_streak_ever": -3}, 1, 1, 900.0, City.DISTRICTS)
	check(int(d.district_reputation.park) == 100 and not d.district_reputation.has("x"), "reputation sanitized")
	check(d.rating_history == [5, 5, 1], "rating sanitized, got %s" % [d.rating_history])
	check(d.best_streak_ever == 0, "best streak sanitized")
	var exported := d.export_profile()
	check(int(exported.version) == 1 and exported.district_reputation.park == 100, "export")
