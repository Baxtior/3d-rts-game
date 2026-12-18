using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>
    /// Звуки оповещений, собранные прямо в коде, без файлов. У каждого события свой узнаваемый
    /// мотив, чтобы игрок понимал, что случилось, не глядя на экран: падающая нота — потеря,
    /// сирена — атака на базу, восходящая — успех.
    /// Если положить запись голоса в Assets/LineOfFire/Resources/Voice/&lt;Имя события&gt;.wav
    /// (например Voice/UnitLost.wav), вместо сигнала прозвучит голос.
    /// </summary>
    public static class AlertSounds
    {
        const int Rate = 44100;
        static readonly Dictionary<AlertType, AudioClip> cache = new Dictionary<AlertType, AudioClip>();

        public static AudioClip Get(AlertType type)
        {
            if (cache.TryGetValue(type, out var clip) && clip != null) return clip;
            clip = Resources.Load<AudioClip>("Voice/" + type);
            if (clip == null) clip = Build(type);
            cache[type] = clip;
            return clip;
        }

        static AudioClip Build(AlertType type)
        {
            var notes = new List<(float freq, float dur, float vol, float wave)>();
            switch (type)
            {
                case AlertType.UnitLost:      // две падающие ноты
                    notes.Add((659f, 0.13f, 0.8f, 0.5f)); notes.Add((440f, 0.22f, 0.8f, 0.5f)); break;
                case AlertType.BaseAttack:    // сирена: три качания
                    for (int i = 0; i < 3; i++) { notes.Add((880f, 0.14f, 1f, 1f)); notes.Add((622f, 0.14f, 1f, 1f)); }
                    break;
                case AlertType.UnderAttack:   // два коротких тревожных импульса
                    notes.Add((523f, 0.09f, 0.9f, 1f)); notes.Add((0f, 0.05f, 0f, 0f)); notes.Add((523f, 0.09f, 0.9f, 1f)); break;
                case AlertType.PointLost:     // нисходящее трезвучие
                    notes.Add((523f, 0.12f, 0.8f, 0.3f)); notes.Add((415f, 0.12f, 0.8f, 0.3f)); notes.Add((311f, 0.25f, 0.8f, 0.3f)); break;
                case AlertType.PointCaptured: // восходящее трезвучие
                    notes.Add((392f, 0.1f, 0.7f, 0f)); notes.Add((523f, 0.1f, 0.7f, 0f)); notes.Add((659f, 0.22f, 0.7f, 0f)); break;
                case AlertType.EnemySpotted:  // двойной «пик» радара
                    notes.Add((1319f, 0.06f, 0.7f, 0f)); notes.Add((0f, 0.06f, 0f, 0f)); notes.Add((1319f, 0.06f, 0.7f, 0f)); break;
                case AlertType.EnemyBaseFound:
                    notes.Add((988f, 0.08f, 0.7f, 0f)); notes.Add((1319f, 0.08f, 0.7f, 0f)); notes.Add((988f, 0.16f, 0.7f, 0f)); break;
                case AlertType.UnitReady:     // мягкий колокольчик
                    notes.Add((784f, 0.2f, 0.45f, 0f)); break;
                case AlertType.BuildingDone:
                    notes.Add((523f, 0.12f, 0.55f, 0f)); notes.Add((784f, 0.25f, 0.55f, 0f)); break;
                case AlertType.EnemyArtillery: // низкий нарастающий гул
                    notes.Add((180f, 0.35f, 1f, 1f)); notes.Add((140f, 0.35f, 1f, 1f)); break;
                default:
                    notes.Add((600f, 0.15f, 0.6f, 0f)); break;
            }

            float total = 0f;
            foreach (var n in notes) total += n.dur;
            int length = Mathf.CeilToInt(total * Rate) + Rate / 20;
            var data = new float[length];
            int pos = 0;
            foreach (var n in notes)
            {
                int count = Mathf.RoundToInt(n.dur * Rate);
                for (int i = 0; i < count && pos + i < length; i++)
                {
                    if (n.freq <= 0f) continue;
                    float t = (float)i / Rate;
                    // Огибающая: быстрая атака, плавный спад — звук не щёлкает.
                    float env = Mathf.Min(1f, i / (0.005f * Rate)) * Mathf.Exp(-3f * t / n.dur);
                    float phase = 2f * Mathf.PI * n.freq * t;
                    float sine = Mathf.Sin(phase) + 0.3f * Mathf.Sin(2f * phase);
                    float square = Mathf.Sign(Mathf.Sin(phase)) * 0.6f;
                    data[pos + i] = Mathf.Lerp(sine, square, n.wave) * env * n.vol * 0.35f;
                }
                pos += count;
            }
            var clip = AudioClip.Create("Alert_" + type, length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
