extends RefCounted
## Небольшой город для тестов и симуляции. Названия взяты из настоящей игры,
## координаты условные (метры, север = -Z).

const DISTRICTS := [
	{"id": "business", "name": "Деловой центр"},
	{"id": "residential", "name": "Жилые кварталы"},
	{"id": "logistics", "name": "Логистический район"},
	{"id": "park", "name": "Городской парк"},
	{"id": "old_town", "name": "Старый город"},
]

const PICKUPS := [
	{"id": "pickup_espresso", "name": "Кофейня «Утро»", "district_id": "business", "position": Vector3(-120, 0, -140)},
	{"id": "pickup_bakery", "name": "Пекарня «Крошка»", "district_id": "old_town", "position": Vector3(60, 0, 30)},
	{"id": "pickup_market", "name": "Городской маркет", "district_id": "residential", "position": Vector3(150, 0, 120)},
]

const DELIVERIES := [
	{"id": "delivery_northstar", "name": "Отель Skyline", "district_id": "business", "position": Vector3(-60, 0, -200)},
	{"id": "delivery_insurance", "name": "Страховой центр", "district_id": "business", "position": Vector3(-170, 0, -90)},
	{"id": "delivery_cinema", "name": "Кинотеатр «Луч»", "district_id": "old_town", "position": Vector3(20, 0, 80)},
	{"id": "delivery_library", "name": "Городская библиотека", "district_id": "old_town", "position": Vector3(110, 0, -10)},
	{"id": "delivery_house_7", "name": "Жилой корпус 7", "district_id": "residential", "position": Vector3(200, 0, 180)},
	{"id": "delivery_house_12", "name": "Жилой корпус 12", "district_id": "residential", "position": Vector3(120, 0, 220)},
	{"id": "delivery_school", "name": "Начальная школа", "district_id": "residential", "position": Vector3(220, 0, 90)},
	{"id": "delivery_sorting", "name": "Сортировочный центр", "district_id": "logistics", "position": Vector3(-200, 0, 180)},
	{"id": "delivery_park_cafe", "name": "Кафе городского парка", "district_id": "park", "position": Vector3(-20, 0, 210)},
]


static func district_name(id: String) -> String:
	for d in DISTRICTS:
		if d.id == id:
			return d.name
	return id


## Кандидаты для цепочки в формате ShiftDirector.deliver(ctx.chain_candidates).
static func chain_candidates() -> Array:
	var out: Array = []
	for d in DELIVERIES:
		out.append({"id": d.id, "name": d.name, "position": d.position, "district_id": d.district_id, "district_name": district_name(d.district_id)})
	return out


## Заказ в том же формате, что city_order_rules.gd (ключи взяты из сборки 0.16.0).
static func make_order(index: int, pickup_index: int, delivery_index: int, order_type: String = "standard", suggested_vehicle: String = "walking") -> Dictionary:
	var p: Dictionary = PICKUPS[pickup_index % PICKUPS.size()]
	var d: Dictionary = DELIVERIES[delivery_index % DELIVERIES.size()]
	var distance: float = (p.position as Vector3).distance_to(d.position)
	var reward: int = roundi(135.0 + 3.5 * distance)
	if order_type == "express":
		reward = roundi(reward * 1.5)
	return {
		"id": "order_%d" % index,
		"type": order_type,
		"title": "%s → %s" % [p.name, d.name],
		"distance": distance,
		"reward": reward,
		"xp": 75 if order_type != "standard" else 50,
		"pickup_id": p.id,
		"pickup_name": p.name,
		"pickup_position": p.position,
		"pickup_district_id": p.district_id,
		"delivery_id": d.id,
		"delivery_name": d.name,
		"delivery_position": d.position,
		"delivery_district_id": d.district_id,
		"delivery_district": district_name(d.district_id),
		"suggested_vehicle": suggested_vehicle,
	}
