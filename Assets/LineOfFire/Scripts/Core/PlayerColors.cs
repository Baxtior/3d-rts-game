using UnityEngine;

namespace LineOfFire.Core
{
    /// <summary>Цвета игроков: 0 — синий (игрок), 1 — красный (противник).</summary>
    public static class PlayerColors
    {
        public static readonly Color Player = new Color(0.25f, 0.45f, 0.85f);
        public static readonly Color Enemy = new Color(0.8f, 0.25f, 0.2f);
        public static readonly Color Neutral = new Color(0.85f, 0.85f, 0.85f);

        public static Color For(int playerId) => playerId == 0 ? Player : playerId == 1 ? Enemy : Neutral;
    }
}
