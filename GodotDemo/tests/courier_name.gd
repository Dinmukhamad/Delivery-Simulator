extends SceneTree
## Ник над персонажем и смена ника в «Профиль / стиль».
## Запуск: godot --headless --path GodotDemo --script tests/courier_name.gd -- --test-mode

var checks: int = 0
var failures: Array[String] = []


func _initialize() -> void:
	call_deferred("_run")


func check(value: bool, message: String) -> void:
	checks += 1
	if not value:
		failures.append(message)
		printerr("FAIL: " + message)


func _run() -> void:
	if not OS.get_cmdline_user_args().has("--test-mode"):
		printerr("Run with -- --test-mode")
		quit(2)
		return
	var app = load("res://main.tscn").instantiate()
	root.add_child(app)
	await process_frame
	await physics_frame
	var label: Label3D = app.player.get_node("CourierName")
	check(label.visible and label.text == str(app.profile["player_name"]), "menu courier shows the profile nickname")

	app._play_solo()
	app._close_modal()
	check(label.visible and label.text == str(app.profile["player_name"]), "solo courier shows the nickname above the character")

	# Свой транспорт: пустой — без ника, с водителем — ник над водителем.
	app._upsert_vehicle(0, {"type": "car", "position": app.player.global_position + Vector3(4, 0, 0), "yaw": 0.0, "occupied": false}, true)
	var car = app.vehicles[0]
	var car_label: Label3D = car.get_node("VehicleOwnerName")
	check(not car_label.visible, "parked car has no nickname above it")
	car.set_occupied(true)
	app.player.set_riding_vehicle(car)
	check(car_label.visible and car_label.text == str(app.profile["player_name"]), "nickname follows the courier into the car")
	check(not label.visible, "courier label hides while riding so the name is not shown twice")
	app.player.set_riding_vehicle(null)
	car.set_occupied(false)
	check(not car_label.visible and label.visible, "nickname returns to the courier after leaving the car")

	# Смена ника.
	app._rename_courier("  Айдос   Курьер  ")
	check(str(app.profile["player_name"]) == "Айдос Курьер", "rename trims and collapses spaces")
	check(label.text == "Айдос Курьер", "courier label updates immediately")
	check(car_label.text == "Айдос Курьер", "own vehicle uses the new nickname when ridden")
	check(app.hud._profile_line(app.profile).contains("Айдос Курьер"), "menu profile line shows the nickname")
	for bad: String in ["", " A ", "Слишком-длинный-ник-курьера-123"]:
		app._rename_courier(bad)
		check(str(app.profile["player_name"]) == "Айдос Курьер", "invalid nickname rejected: '%s'" % bad)
	check(app.hud._customization_notice.text.contains("от 2 до"), "invalid nickname explains the limits")

	# Поле в «Профиль / стиль» заполнено текущим ником и отправляет его по Enter.
	app._close_modal()
	app._pause()
	app.state = "menu"
	app._open_customization()
	var field: LineEdit = app.hud.find_child("CourierNameInput", true, false)
	check(field != null and field.text == "Айдос Курьер", "name field shows the current nickname")
	if field != null:
		field.text = "Дана"
		field.text_submitted.emit(field.text)
		check(str(app.profile["player_name"]) == "Дана" and label.text == "Дана", "Enter in the name field renames the courier")

	app.queue_free()
	await process_frame
	await create_timer(0.25).timeout
	print("COURIER_NAME_TESTS: %d checks, %d failures" % [checks, failures.size()])
	quit(0 if failures.is_empty() else 1)
