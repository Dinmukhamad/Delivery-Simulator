extends SceneTree
## Модуль расширения внутри настоящей игры (одиночная смена).
## Запуск: godot --headless --path GodotDemo --script tests/gameplay_expansion_game.gd -- --test-mode --expansion

var checks: int = 0
var failures: Array[String] = []


func _initialize() -> void:
	call_deferred("_run")


func check(value: bool, message: String) -> void:
	checks += 1
	if not value:
		failures.append(message)
		printerr("FAIL: " + message)


func _only(app, id: String) -> Dictionary:
	var cfg: Dictionary = app.expansion_config.duplicate(true)
	for key in cfg["modifiers"]:
		cfg["modifiers"][key]["chance"] = 1.0 if key == id else 0.0
	return cfg


func _start(app, modifier: String, level: int) -> void:
	app.expansion_config = _only(app, modifier)
	app.profile["xp"] = 150 * level * level
	app.profile["level"] = app._level_for_xp(int(app.profile["xp"]))
	app.orders.clear()
	app.active_order.clear()
	app._begin_shift()
	app._close_modal()


func _first_with(app, modifier: String) -> Dictionary:
	for order: Dictionary in app.orders:
		if (order.get("expansion", {}).get("modifiers", []) as Array).has(modifier):
			return order
	return {}


## Телепорт к точке; ждём, пока курьер встанет на землю (до 10 физических кадров).
func _walk_to(app, target: Vector3) -> void:
	app.player.global_position = target + Vector3.UP * 0.15
	for i in 10:
		await physics_frame
		await process_frame
		if app._can_interact():
			return


func _run() -> void:
	var args := OS.get_cmdline_user_args()
	if not args.has("--test-mode") or not args.has("--expansion"):
		printerr("Run with -- --test-mode --expansion")
		quit(2)
		return
	var app = load("res://main.tscn").instantiate()
	root.add_child(app)
	await process_frame
	await physics_frame
	check(app.expansion_enabled, "expansion enabled by flag")

	# 1. Обычная смена: заказы украшены, доставка платит не меньше штатного.
	app._play_solo()
	app._close_modal()
	check(app._expansion_running, "expansion starts with solo shift")
	check(not app.orders.is_empty() and app.orders.all(func(o): return o.has("expansion")), "every order has customer data")
	check(app.director.contracts.size() == 3, "three shift contracts")
	var order: Dictionary = app.orders[0]
	var base_reward: int = int(order["reward"])
	var money_before: int = int(app.profile["money"])
	app._accept_order(int(order["id"]))
	check(app.director.has_active_order(), "director tracks accepted order")
	await _walk_to(app, app._target_position())
	app._interact()
	check(app.active_order.get("state") == "PickedUp", "pickup works")
	if app._expansion_hidden():
		await _walk_to(app, app.active_order["delivery_position"])
		app._expansion_process(1.0)
	await _walk_to(app, app._target_position())
	app._interact()
	check(app.active_order.is_empty() or int(app.active_order.get("chain_leg", 0)) > 0, "delivery completes")
	check(int(app.profile["money"]) - money_before >= base_reward, "fast delivery pays at least the base reward")
	check(app.hud._deliveries.text.contains("Серия"), "HUD shows streak and rating")
	check(app.hud._orders_hint.text.contains("Контракты смены"), "orders board shows contracts")
	check(int(app.director.district_reputation.values().reduce(func(a, b): return a + b, 0)) > 0, "district reputation grows")

	# 2. Адрес по подсказке: маркер скрыт, навигация ведёт в район, вблизи адрес открывается.
	_start(app, "mystery", 3)
	var mystery: Dictionary = _first_with(app, "mystery")
	check(not mystery.is_empty(), "mystery order on the board")
	if not mystery.is_empty():
		app._accept_order(int(mystery["id"]))
		await _walk_to(app, app._target_position())
		app._interact()
		check(app._expansion_hidden(), "destination hidden after pickup")
		check(not app._guidance_target().is_equal_approx(app.active_order["delivery_position"]), "navigation leads to district, not to the exact door")
		check(app.hud._order_title.text.contains("подсказке"), "HUD hides the address")
		await _walk_to(app, app.active_order["delivery_position"])
		app._expansion_process(1.0)
		check(not app._expansion_hidden(), "address revealed nearby")
		app._interact()
		check(app.active_order.is_empty(), "mystery delivered")

	# 3. Цепочка: заказ продолжается к новым точкам и закрывается на последней.
	_start(app, "chain", 4)
	var chain: Dictionary = _first_with(app, "chain")
	check(not chain.is_empty(), "chain order on the board")
	if not chain.is_empty():
		app._accept_order(int(chain["id"]))
		await _walk_to(app, app._target_position())
		app._interact()
		var stops: int = 0
		while not app.active_order.is_empty() and stops < 5:
			await _walk_to(app, app._target_position())
			app._interact()
			stops += 1
			if not app.active_order.is_empty():
				check(app.player.is_carrying, "courier still carries parcel between chain stops")
				check(int(app.active_order.get("chain_leg", 0)) == stops, "chain leg advances")
		check(app.active_order.is_empty(), "chain finishes")
		check(stops >= 2, "chain had extra stops, got %d" % stops)

	# 4. Тяжёлая посылка: без бега и без велосипеда.
	_start(app, "heavy", 3)
	var heavy: Dictionary = _first_with(app, "heavy")
	check(not heavy.is_empty(), "heavy order on the board")
	if not heavy.is_empty():
		app._accept_order(int(heavy["id"]))
		await _walk_to(app, app._target_position())
		app._interact()
		app._expansion_process(1.0)
		check(not bool(app.player.movement_limits.get("can_sprint", true)), "heavy parcel blocks sprint")
		check(float(app.player.movement_limits.get("walk_speed_multiplier", 1.0)) < 1.0, "heavy parcel slows walking")
		check(not app.director.can_use_vehicle("bicycle") and app.director.can_use_vehicle("car"), "heavy parcel forbids bicycle")
		app._abandon_order()
		app._expansion_process(1.0)
		check(bool(app.player.movement_limits.get("can_sprint", false)), "limits lifted after abandoning")
		check(app.director.streak == 0, "abandon resets streak")

	# 5. Просрочка экспресса проходит через модуль, конец смены сохраняет прогресс.
	_start(app, "none", 3)
	app._accept_order(int(app.orders[0]["id"]))
	app._abandon_order(true)
	check(app.active_order.is_empty() and not app.director.has_active_order(), "expired order cleared in game and module")
	app._end_shift()
	check(app.hud._results_numbers.text.contains("Контракт") or app.hud._results_numbers.text.contains("•") or app.hud._results_numbers.text.contains("✓"), "results show contracts")
	check(app.profile.get("expansion", {}) is Dictionary and app.profile["expansion"].has("district_reputation"), "profile keeps expansion progress")
	check(not app._expansion_running, "expansion stops with the shift")

	app.queue_free()
	await process_frame
	await create_timer(0.25).timeout
	print("GAMEPLAY_EXPANSION_GAME_TESTS: %d checks, %d failures" % [checks, failures.size()])
	quit(0 if failures.is_empty() else 1)
