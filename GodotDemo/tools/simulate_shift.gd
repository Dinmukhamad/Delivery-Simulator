extends SceneTree
## Демонстрация: проигрывает смену из 12 заказов и печатает, что видел бы игрок.
## Запуск: godot --headless --path GodotDemo --script tools/simulate_shift.gd -- 2026 6
##   первый аргумент — seed смены, второй — уровень курьера.

const Director := preload("res://scripts/shift_director.gd")
const City := preload("res://tests/gameplay_expansion_city.gd")


func _init() -> void:
	var args := OS.get_cmdline_user_args()
	var seed_value: int = int(args[0]) if args.size() > 0 else 2026
	var level: int = int(args[1]) if args.size() > 1 else 6
	var rng := RandomNumberGenerator.new()
	rng.seed = seed_value

	var director := Director.new()
	var start := director.start_shift(Director.load_config(), {}, level, seed_value, 900.0, City.DISTRICTS)
	_print_block("СМЕНА · уровень %d · seed %d" % [level, seed_value], start.messages)
	for incident in start.incidents:
		print("  план: %s — %d:%02d–%d:%02d" % [incident.name, int(incident.start) / 60, int(incident.start) % 60, int(incident.end) / 60, int(incident.end) % 60])

	var now := 0.0
	var total_game := 0
	var total_extra := 0
	var vehicles := ["walking", "bicycle", "scooter", "car"]
	for i in 12:
		var raw := City.make_order(i, rng.randi_range(0, 2), rng.randi_range(0, 8), "express" if rng.randf() < 0.25 else "standard", vehicles[mini(level / 2, 3)])
		var order := director.decorate_order(raw)
		var vehicle: String = String(raw.suggested_vehicle)
		if not (order.expansion.effects.allowed_vehicles as Array).has(vehicle):
			vehicle = "walking"
		print("\n%s · заказ %d · %s" % [_clock(now), i + 1, order.title])
		print("  доска: %s · до %d ₸" % [order.expansion.board_line, int(order.expansion.reward_preview)])
		var accepted := director.accept(order, now, vehicle)
		for m in accepted.messages:
			print("  > ", m)
		if rng.randf() < 0.07:
			now += 30.0
			for m in director.abandon(now).messages:
				print("  ✗ ", m)
			continue

		# Едем к точке получения, потом к клиенту. Игрок иногда задерживается.
		var expected: float = float(accepted.expected_seconds)
		now += expected * rng.randf_range(0.2, 0.35)
		for m in director.pickup(now).messages:
			print("  > ", m)
		var legs := 0
		while true:
			var target: Vector3 = director.current_destination().position
			var travel := expected * rng.randf_range(0.35, 1.0) * (2.2 if rng.randf() < 0.12 else 1.0)
			var step := travel / 4.0
			for s in 4:
				now += step
				var near: Vector3 = target + Vector3(10, 0, 10) if s == 3 else Vector3(9999, 0, 9999)
				for e in director.update(now, near):
					print("  ! ", e.message)
			var quality := -1
			if order.type == "fragile":
				quality = rng.randi_range(55, 100)
			var result := director.deliver(now, {
				"base_reward": int(order.reward) if legs == 0 else 0,
				"base_xp": int(order.xp),
				"quality": quality,
				"vehicle": vehicle,
				"chain_candidates": City.chain_candidates(),
			})
			total_game += int(result.game_reward)
			total_extra += int(result.extra_money)
			for m in result.messages:
				print("  ★ ", m)
			print("  = игра платит %d ₸, расширение добавляет %+d ₸, XP %d" % [int(result.game_reward), int(result.extra_money), int(result.xp)])
			legs += 1
			if (result.continue_to as Dictionary).is_empty():
				break
			expected = maxf(40.0, float(result.continue_to.distance) / 4.5 + 20.0)
		now += rng.randf_range(10.0, 25.0)

	var summary := director.end_shift()
	_print_block("ИТОГИ СМЕНЫ", summary.lines)
	print("Штатно: %d ₸ · сверху от расширения: %+d ₸" % [total_game, total_extra])
	print("Контрактов выполнено: %d из %d" % [int(summary.contracts_done), director.contracts.size()])
	quit(0)


func _print_block(title: String, lines: Array) -> void:
	print("\n=== %s ===" % title)
	for line in lines:
		print(line)


func _clock(seconds: float) -> String:
	return "[%02d:%02d]" % [int(seconds) / 60, int(seconds) % 60]
