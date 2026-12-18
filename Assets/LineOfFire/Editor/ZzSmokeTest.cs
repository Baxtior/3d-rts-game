using System.IO;
using LineOfFire.Units;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ZzSmokeTest
{
    static int frames, errors;
    static string first = "";
    static Unit btr, enemy;
    static string dir;
    static float t0 = -1f; static int stage;

    public static void Run()
    {
        dir = System.Environment.GetEnvironmentVariable("SHOT_DIR");
        EditorSceneManager.OpenScene("Assets/LineOfFire/Scenes/TestBattle.unity");
        Application.logMessageReceived += (msg, st, type) =>
        {
            if ((type == LogType.Error || type == LogType.Exception) && !st.Contains("UnityEditor.Search") && !msg.Contains("UnityEditor.Search"))
            { errors++; if (first == "") first = msg + " | " + st; }
        };
        EditorApplication.update += Tick;
        EditorApplication.isPlaying = true;
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        frames++;
        if (frames == 30)
        {
            var lobby = Object.FindAnyObjectByType<LineOfFire.Bootstrap.LobbyMenu>();
            if (lobby != null) Object.Destroy(lobby);
            Object.FindAnyObjectByType<LineOfFire.Bootstrap.TestBattleBootstrap>().StartBattle(LineOfFire.Network.NetMode.Offline, null);
        }
        if (frames == 60)
        {
            // Спавним БТР через фабрику рядом с армией игрока.
            Vector3 p = Vector3.zero;
            foreach (var u in Unit.All) if (u.OwnerId == 0) { p = u.transform.position; break; }
            btr = UnitFactory.Create("apc", Faction.Aegis, 0, p + Vector3.right * 12f, Vector3.forward);
            Debug.Log("SMOKE btr=" + (btr != null) + " anim=" + (btr != null && btr.GetComponentInChildren<TankAnimator>() != null));
            btr.MoveTo(btr.transform.position + Vector3.forward * 60f);
            t0 = Time.time;
        }
        if (stage == 0 && t0 > 0 && Time.time > t0 + 2f) { stage = 1; Shot("btr_move", btr.transform.position, btr.transform.forward); var w = btr.transform.Find("Body/BtrModel/Hull/Wheel_0"); Debug.Log("SMOKE wheel0=" + (w ? w.localEulerAngles.ToString() : "none")); }
        if (stage == 1 && Time.time > t0 + 3f)
        {
            stage = 2;
            btr.Stop();
            var anim = btr.GetComponentInChildren<TankAnimator>();
            typeof(TankAnimator).GetMethod("AimAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(anim, new object[] { btr.transform.position + btr.transform.right * 20f + Vector3.up * 8f, 1000f });
        }
        if (stage == 2 && Time.time > t0 + 3.3f)
        {
            stage = 3;
            Shot("btr_aim", btr.transform.position, btr.transform.forward);
            var m = btr.GetComponentInChildren<TankAnimator>().Muzzle;
            Debug.Log("SMOKE muzzle=" + (m ? (m.position - btr.transform.position).ToString() : "none"));
            btr.TakeDamage(100000f, null);
        }
        if (stage == 3 && Time.time > t0 + 4f)
        {
            stage = 4;
            var wreck = GameObject.Find("BtrWreck");
            Debug.Log("SMOKE wreck=" + (wreck != null));
            if (wreck != null) Shot("btr_wreck", wreck.transform.position, wreck.transform.forward);
            Debug.Log("SMOKE errors=" + errors + " frames=" + frames + " first=" + first);
            EditorApplication.Exit(errors == 0 ? 0 : 1);
        }
    }

    static void Shot(string name, Vector3 p, Vector3 f)
    {
        Vector3 side = Vector3.Cross(Vector3.up, f).normalized;
        var go = new GameObject("ShotCam");
        var cam = go.AddComponent<Camera>();
        cam.fieldOfView = 40f;
        go.transform.position = p + side * 9f + f * 6f + Vector3.up * 5f;
        go.transform.LookAt(p + Vector3.up * 1.2f);
        var rt = new RenderTexture(1000, 700, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1000, 700, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1000, 700), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        Object.Destroy(rt);
        Object.Destroy(go);
    }
}
