using System.Collections.Generic;
using UnityEngine;

namespace DeliverySim
{
    /// <summary>Точка получения или адрес доставки. Позиция в игровом пространстве.</summary>
    public sealed class CityPoint
    {
        public string Id;
        public string Name;
        public Vector3 Position;
        public string DistrictId;
        public string DistrictName;
    }

    /// <summary>Заказ. Поля повторяют словарь заказа из city_order_rules.gd.</summary>
    public sealed class Order
    {
        public int Id;
        public string Title = "";
        public string Type = "standard";
        public string TypeName = "Стандарт";
        public string PickupName = "";
        public string DeliveryName = "";
        public Vector3 PickupPosition;
        public Vector3 DeliveryPosition;
        public string PickupId = "";
        public string DeliveryId = "";
        public string PickupDistrict = "";
        public string DeliveryDistrict = "";
        public string PickupDistrictId = "";
        public string DeliveryDistrictId = "";
        public string DistrictRoute = "";
        public string RouteBand = "local";
        public string SuggestedVehicle = "walk";
        public float Distance;
        public int BaseReward;
        public int Reward;
        public int RequiredLevel = 1;
        public int Xp;
        public float TimeLimit;
        public string State = "Available";
        public bool Locked;
        public float Remaining;

        // Хрупкий груз
        public float Quality = 100f;
        public int QualityBonusMax;
        public int QualityBonus;
        public long LastImpactMsec = -1;

        // Городское событие «Обеденный час»
        public string EventId = "";
        public string EventName = "";
        public float EventStartsAt;
        public float EventEndsAt;
        public float EventBonusMultiplier = 1.5f;
        public int EventBonus;
        public float EventRemaining;
        public int EventBonusMoney;
        public bool EventBonusAvailable;

        // Расширение одиночной смены
        public OrderExpansion Expansion;
        public int ChainLeg;
        public bool HasExpansionAnchor;
        public Vector3 ExpansionAnchor;

        // Сетевая смена (LAN): владелец и время на стороне Host
        public int OwnerId;
        public long AcceptedMsec;
        public long PickupMsec;
        public long DeadlineMsec;
        public List<long[]> HandoffHistory = new List<long[]>();

        public bool IsEventOrder { get { return !string.IsNullOrEmpty(EventId); } }
        public bool IsFragile { get { return Type == "fragile"; } }
        public bool IsExpress { get { return Type == "express"; } }
        public bool PickedUp { get { return State == "PickedUp"; } }

        public Order Clone()
        {
            var copy = (Order)MemberwiseClone();
            copy.HandoffHistory = new List<long[]>(HandoffHistory);
            return copy;
        }
    }
}
