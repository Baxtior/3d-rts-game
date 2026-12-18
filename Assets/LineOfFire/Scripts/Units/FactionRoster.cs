using System;
using LineOfFire.Base;
using LineOfFire.Economy;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Асимметрия фракций — главное правило №1: никакой уравниловки, каждая сторона играет
    /// в свою игру и должна ощущаться имбой.
    ///
    /// «Эгида» — точечное качество. Мало бойцов, но каждый дорогой и сильный: бронежилеты,
    /// точное оружие, дальний обзор. Глаза в небе (дроны, разведка с воздуха), РЭБ, ПТРК вместо
    /// РПГ и высокоточный удар. Танков нет: броню бьют ПТРК и FPV-дроны.
    ///
    /// «Монолит» — броня и позиционка. Дешёвая массовая пехота, дешёвые и крепкие танки,
    /// быстрые окопы, крепкие постройки, огневой вал артиллерии. Дронов и РЭБ нет — разведка
    /// только глазами войск, вслепую.
    ///
    /// «Синдикат» (ЧВК, масса и раш) — следующая фракция; пока играет как «Монолит».
    /// </summary>
    public static class FactionRoster
    {
        public static string Name(Faction f)
        {
            switch (f)
            {
                case Faction.Aegis: return "Эгида";
                case Faction.Monolith: return "Монолит";
                default: return "Синдикат";
            }
        }

        public static string Motto(Faction f)
        {
            switch (f)
            {
                case Faction.Aegis: return "Точечное качество: элита в бронежилетах, дроны, РЭБ, ПТРК, высокоточный удар. Танков нет.";
                case Faction.Monolith: return "Броня и позиционка: дешёвая пехота и танки, быстрые окопы, крепкие постройки, огневой вал. Дронов нет.";
                default: return "ЧВК: масса и раш.";
            }
        }

        public static Faction Opponent(Faction f) => f == Faction.Aegis ? Faction.Monolith : Faction.Aegis;

        /// <summary>
        /// Фракция игрока. Надёжнее всего — по его штабу (он приходит и клиенту сетевой игры),
        /// иначе — как зарегистрировали в экономике.
        /// </summary>
        public static Faction Of(int playerId)
        {
            Unit hq = StructureUtil.FindHeadquarters(playerId);
            if (hq != null) return hq.Faction;
            return PlayerEconomy.Get(playerId).Faction;
        }

        public static void Apply(UnitDefinition d, Faction f)
        {
            if (d == null || d.factionApplied) return;
            d.factionApplied = true;
            switch (f)
            {
                case Faction.Aegis: ApplyAegis(d); break;
                default: ApplyMonolith(d); break;
            }
        }

        // ---------- «Эгида» ----------

        static void ApplyAegis(UnitDefinition d)
        {
            if (d.IsInfantry)
            {
                // Элита: бронежилет класса 4–5, оптика, выучка. Дорого и долго, зато каждый стоит двоих.
                d.damageTaken = 0.75f;
                d.sightRange += 15f;
                d.costSupply = Mathf.RoundToInt(d.costSupply * 1.5f);
                d.buildTime *= 1.3f;
                d.weapon = d.weapon.Clone();
                d.weapon.accuracy = Mathf.Min(0.9f, d.weapon.accuracy * 1.3f);
                d.weapon.moveAccuracy = Mathf.Min(1f, d.weapon.moveAccuracy * 1.3f);
                d.loadKg += 6f; // плита и оптика
                d.speed = UnitPhysics.InfantrySpeed(d.loadKg);
            }
            switch (d.key)
            {
                case "rifleman": d.displayName = "Оператор"; break;
                case "at":
                    // ПТРК: управляемая ракета — бьёт далеко и точно, перезаряжается долго.
                    d.displayName = "Расчёт ПТРК";
                    d.weapon.name = "ПТРК";
                    d.weapon.range = 85f;
                    d.weapon.accuracy = 0.85f;
                    d.weapon.moveAccuracy = 0f;
                    d.weapon.damage = 90f;
                    d.weapon.burstPause = 11f;
                    d.sightRange += 10f;
                    break;
                case "recon_drone":
                    d.costSupply = 70;
                    d.batterySeconds *= 1.6f;
                    d.sightRange *= 1.25f;
                    break;
                case "fpv":
                    d.costSupply = 35;
                    d.buildTime *= 0.6f;
                    break;
                case "ew":
                    d.costSupply = Mathf.RoundToInt(d.costSupply * 0.8f);
                    break;
                case "factory":
                    d.produces = Without(d.produces, "tank");
                    break;
            }
        }

        // ---------- «Монолит» ----------

        static void ApplyMonolith(UnitDefinition d)
        {
            if (d.IsInfantry)
            {
                // Масса: дёшево и быстро, числом.
                d.costSupply = Mathf.RoundToInt(d.costSupply * 0.8f);
                d.buildTime *= 0.75f;
            }
            if (d.isStructure) d.maxHealth *= 1.4f;
            switch (d.key)
            {
                case "rifleman": d.displayName = "Мотострелок"; break;
                case "engineer":
                    d.displayName = "Сапёр";
                    d.workRate = 1.8f; // окопы втрое быстрее «Эгиды» с учётом числа сапёров
                    d.costSupply = 50;
                    break;
                case "tank":
                    d.costFuel = 100;
                    d.costSupply = Mathf.RoundToInt(d.costSupply * 0.8f);
                    d.maxHealth *= 1.2f;
                    d.buildTime *= 0.8f;
                    break;
                case "apc":
                    d.maxHealth *= 1.15f;
                    break;
                case "hq":
                    d.produces = Without(d.produces, "recon_drone");
                    break;
                case "barracks":
                    d.produces = Without(d.produces, "fpv");
                    break;
                case "factory":
                    d.produces = Without(d.produces, "ew");
                    break;
            }
        }

        static string[] Without(string[] list, string key) =>
            list == null ? Array.Empty<string>() : Array.FindAll(list, k => k != key);

        /// <summary>Может ли фракция вообще иметь такой юнит (для ИИ и проверок хоста).</summary>
        public static bool Has(Faction f, string key)
        {
            if (f == Faction.Aegis) return key != "tank";
            return key != "recon_drone" && key != "fpv" && key != "ew";
        }
    }
}
