using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Физика движения: из массы, мощности и веса снаряжения получаются скорость, разгон,
    /// торможение и поворот. Скорости в игре сжаты примерно в 2,5 раза против реальных
    /// (иначе карта пролетается за секунды), но соотношения между юнитами — как в жизни.
    /// </summary>
    public static class UnitPhysics
    {
        const float BodyKg = 80f;          // боец без снаряжения
        const float UnloadedRun = 6.2f;    // м/с — бег налегке (в масштабе игры)
        const float Gravity = 9.81f;

        // ---------- Пехота ----------

        /// <summary>Скорость бега бойца с грузом: каждый килограмм на себе замедляет.</summary>
        public static float InfantrySpeed(float loadKg) =>
            UnloadedRun * (1f - 0.9f * Mathf.Clamp(loadKg, 0f, 60f) / BodyKg);

        /// <summary>Разгон и остановка бойца, м/с²: тяжело нагруженный набирает ход и гасит его дольше.</summary>
        public static float InfantryAcceleration(float loadKg) => 6f * BodyKg / (BodyKg + Mathf.Max(0f, loadKg));

        /// <summary>Скорость разворота бойца, °/с.</summary>
        public static float InfantryTurnRate(float loadKg) => 600f * BodyKg / (BodyKg + Mathf.Max(0f, loadKg));

        /// <summary>Замедление бойца в гору: чем тяжелее груз, тем сильнее.</summary>
        public static float InfantrySlopeFactor(float grade, float loadKg)
        {
            if (grade <= 0f) return 1f;
            return 1f / (1f + grade * (1f + loadKg / 40f));
        }

        // ---------- Техника ----------

        static float MassTons(UnitDefinition d) => Mathf.Max(0.5f, d.massKg / 1000f);

        /// <summary>Удельная мощность, кВт/т — главный показатель «резвости» машины.</summary>
        public static float PowerToWeight(UnitDefinition d) =>
            d.enginePowerKw > 0f ? d.enginePowerKw / MassTons(d) : 10f;

        /// <summary>
        /// Разгон, м/с²: тяга двигателя F = P / v на скорости ~8 м/с, минус потери в трансмиссии,
        /// но не больше, чем позволяет сцепление с грунтом.
        /// </summary>
        public static float VehicleAcceleration(UnitDefinition d)
        {
            float power = (d.enginePowerKw > 0f ? d.enginePowerKw : 150f) * 1000f;
            float a = 0.8f * power / (Mathf.Max(500f, d.massKg) * 8f);
            return Mathf.Clamp(a, 0.4f, 0.5f * Gravity);
        }

        /// <summary>Торможение, м/с²: чем больше масса, тем больше инерция и длиннее тормозной путь.</summary>
        public static float VehicleBraking(UnitDefinition d) => 1f + 9f / Mathf.Sqrt(MassTons(d));

        /// <summary>Разворот гусеничной машины на месте, °/с — от удельной мощности.</summary>
        public static float PivotRate(UnitDefinition d) => Mathf.Clamp(2f * PowerToWeight(d), 15f, 60f);

        /// <summary>Скорость поворота колёсной машины, °/с: на ходу по радиусу разворота, на месте не крутится.</summary>
        public static float WheeledYawRate(UnitDefinition d, float speed) =>
            Mathf.Abs(speed) / Mathf.Max(3f, d.turnRadius) * Mathf.Rad2Deg;

        /// <summary>Замедление машины в гору: чем меньше кВт на тонну, тем сильнее.</summary>
        public static float VehicleSlopeFactor(UnitDefinition d, float grade)
        {
            if (grade <= 0f) return 1f;
            return 1f / (1f + grade * 30f / PowerToWeight(d));
        }
    }
}
