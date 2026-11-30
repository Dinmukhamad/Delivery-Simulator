extends SceneTree
## Баланс: сколько расширение добавляет к штатному доходу.
## Прогоняет много смен на разных seed и уровнях, игрок средней аккуратности.
## Запуск: godot --headless --path GodotDemo --script tools/balance_report.gd -- 200

const Director := preload("res://scripts/shift_director.gd")
const City := preload("res://tests/gameplay_expansion_city.gd")
const LEVELS := [2, 5, 8]
const ORDERS_PER_SHIFT := 12


func _init() -> void:
	var args := OS.get_cmdline_user_args()
	var shifts: int = int(args[0]) if args.size() > 0 else 200
	var config := Director.load_config(args[1] if args.size() > 1 else Director.CONFIG_PATH)
	print("Смен на уровень: %d · заказов в смене: %d" % [shifts, ORDERS_PER_SHIFT])
	print("уровень | прибавка | из неё: заказ / чаевые / контракты | ★ сред. | контрактов")
	var all_base := 0.0
	var all_extra := 0.0
	for level in LEVELS:
		var sums := {"base": 0.0, "extra": 0.0, "order": 0.0, "tips": 0.0, "contracts": 0.0, "stars": 0.0, "deliveries": 0.0, "contracts_done": 0.0}
		for s in shifts:
			_play_shift(config, level, 1000 + s, sums)
		all_base += sums.base
		all_extra += sums.extra
		print("%7d | %+7.1f%% | %+5.1f%% / %+5.1f%% / %+5.1f%% | %5.2f | %4.2f из 3" % [
			level,
			100.0 * sums.extra / sums.base,
			100.0 * sums.order / sums.base,
			100.0 * sums.tips / sums.base,
			100.0 * sums.contracts / sums.base,
			sums.stars / sums.deliveries,
			sums.contracts_done / float(shifts),
		])
	print("ИТОГО прибавка: %+.1f%%" % (100.0 * all_extra / all_base))
	quit(0)


func _play_shift(config: Dictionary, level: int, seed_value: int, sums: Dictionary) -> void:
	var rng := RandomNumberGenerator.new()
	rng.seed = seed_value * 7919 + level
	var director := Director.new()
	director.start_shift(config, {}, level, seed_value, 900.0, City.DISTRICTS)
	var vehicles := ["walking", "bicycle", "scooter", "car"]
	var now := 0.0
	for i in ORDERS_PER_SHIFT:
		var raw := City.make_order(i, rng.randi_range(0, 2), rng.randi_range(0, 8), "express" if level >= 3 and rng.randf() < 0.25 else "standard", vehicles[mini(level / 2, 3)])
		var order := director.decorate_order(raw)
		var vehicle: String = String(raw.suggested_vehicle)
		if not (order.expansion.effects.allowed_vehicles as Array).has(vehicle):
			vehicle = "walking"
		var accepted := director.accept(order, now, vehicle)
		if rng.randf() < 0.07:
			now += 30.0
			director.abandon(now)
			continue
		var expected: float = float(accepted.expected_seconds)
		now += expected * rng.randf_range(0.2, 0.35)
		director.pickup(now)
		var legs := 0
		while true:
			var target: Vector3 = director.current_destination().position
			now += expected * rng.randf_range(0.35, 1.0) * (2.2 if rng.randf() < 0.12 else 1.0)
			director.update(now, target)
			var result := director.deliver(now, {
				"base_reward": int(order.reward) if legs == 0 else 0,
				"base_xp": int(order.xp),
				"vehicle": vehicle,
				"chain_candidates": City.chain_candidates(),
			})
			sums.base += float(result.game_reward)
			sums.extra += float(result.extra_money)
			sums.tips += float(result.tip)
			sums.contracts += float(result.contract_money)
			sums.order += float(result.extra_money) - float(result.tip) - float(result.contract_money)
			sums.stars += float(result.stars)
			sums.deliveries += 1.0
			legs += 1
			if (result.continue_to as Dictionary).is_empty():
				break
			expected = maxf(40.0, float(result.continue_to.distance) / 4.5 + 20.0)
		now += rng.randf_range(10.0, 25.0)
	sums.contracts_done += float(director.end_shift().contracts_done)
