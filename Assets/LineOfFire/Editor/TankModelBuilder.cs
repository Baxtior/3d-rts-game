using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace LineOfFire.EditorTools
{
    /// <summary>
    /// Готовит модель танка для игры. В файле "T-80BVM Main Battle Tank" (Sketchfab) все детали слиты
    /// в куски по материалам, отдельных башни и пушки нет. Скрипт режет треугольники по положению
    /// на корпус, башню и пушку и сохраняет префаб Resources/Models/T80/T80_Split.prefab:
    ///
    ///   T80 → Hull (качается на ходу) → Turret (поворачивается) → Gun (поднимается, откатывается) → Muzzle
    ///
    /// Собирается сам при открытии проекта, если префаба ещё нет (в репозитории его нет: меши весят ~50 МБ),
    /// и заново после переимпорта модели. Вручную: меню "Line of Fire → Rebuild Tank Model".
    /// Координаты ниже — в метрах, модель смотрит вдоль +Z, низ гусениц на y = 0.
    /// </summary>
    [InitializeOnLoad]
    public static class TankModelBuilder
    {
        static TankModelBuilder()
        {
            EditorApplication.delayCall += EnsureBuilt;
        }

        /// <summary>Собрать префаб, если его нет, а модель уже импортирована.</summary>
        public static void EnsureBuilt()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            // Префаб старой сборки (без LOD) тоже пересобирается: в новой сетка упрощена.
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab != null && prefab.GetComponent<LODGroup>() != null &&
                AssetDatabase.LoadAssetAtPath<Mesh>(MeshesPath) != null) return;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath) == null) return;
            Build();
        }

        /// <summary>После (пере)импорта файла модели собираем танк заново.</summary>
        class Postprocessor : AssetPostprocessor
        {
            static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
            {
                foreach (var path in imported)
                    if (path == SourcePath)
                    {
                        EditorApplication.delayCall += Build;
                        return;
                    }
            }
        }

        const string SourcePath = "Assets/LineOfFire/Resources/Models/T80/scene.gltf";
        const string PrefabPath = "Assets/LineOfFire/Resources/Models/T80/T80_Split.prefab";
        const string MeshesPath = "Assets/LineOfFire/Resources/Models/T80/T80_Meshes.asset";

        // Узлы файла, целиком относящиеся к пушке: ствол с эжектором, дульный срез, маска пушки.
        static readonly HashSet<string> GunNodes = new HashSet<string> { "Object_28", "Object_9", "Object_16" };

        // Башня: всё выше крыши корпуса в пределах погона и кормовой ниши.
        const float HullRoof = 1.47f;
        const float TurretHalfWidth = 1.55f;
        const float TurretFront = 1.75f;   // по +Z (к носу)
        const float TurretRear = -2.1f;

        const float HullPivotHeight = 1.0f;

        enum Part { Hull, Turret, Gun }

        class Builder
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Vector4> t = new List<Vector4>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int> idx = new List<int>();
            public bool hasTangents = true;
        }

        [MenuItem("Line of Fire/Rebuild Tank Model")]
        public static void Build()
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(SourcePath);
            if (source == null)
            {
                Debug.LogError($"[Line of Fire] Нет модели танка: {SourcePath}");
                return;
            }

            var inst = Object.Instantiate(source);
            // Поворот корня не трогаем: в нём перевод осей модели (Z вверх -> Y вверх).
            inst.transform.position = Vector3.zero;

            var builders = new Dictionary<(Part, Material), Builder>();
            var stats = new StringBuilder();
            Vector3 gunMin = Vector3.one * 1e9f, gunMax = Vector3.one * -1e9f;
            float mantletRear = 1e9f;
            Bounds turretBounds = default;
            bool hasTurret = false;

            foreach (var mf in inst.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = mf.sharedMesh;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mesh == null || mr == null) continue;
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                bool wholeGun = GunNodes.Contains(mf.name);

                using (var dataArray = Mesh.AcquireReadOnlyMeshData(mesh))
                {
                    var data = dataArray[0];
                    int vc = data.vertexCount;
                    var pos = new NativeArray<Vector3>(vc, Allocator.Temp);
                    var nor = new NativeArray<Vector3>(vc, Allocator.Temp);
                    var tan = new NativeArray<Vector4>(vc, Allocator.Temp);
                    var uv0 = new NativeArray<Vector2>(vc, Allocator.Temp);
                    data.GetVertices(pos);
                    bool hasN = data.HasVertexAttribute(VertexAttribute.Normal);
                    bool hasT = data.HasVertexAttribute(VertexAttribute.Tangent);
                    bool hasUV = data.HasVertexAttribute(VertexAttribute.TexCoord0);
                    if (hasN) data.GetNormals(nor);
                    if (hasT) data.GetTangents(tan);
                    if (hasUV) data.GetUVs(0, uv0);

                    var world = new Vector3[vc];
                    for (int i = 0; i < vc; i++) world[i] = m.MultiplyPoint3x4(pos[i]);

                    var mats = mr.sharedMaterials;
                    int[] counts = new int[3];
                    for (int sub = 0; sub < data.subMeshCount; sub++)
                    {
                        Material mat = mats[Mathf.Min(sub, mats.Length - 1)];
                        var desc = data.GetSubMesh(sub);
                        if (desc.topology != MeshTopology.Triangles) continue;
                        var indices = new NativeArray<int>(desc.indexCount, Allocator.Temp);
                        data.GetIndices(indices, sub);
                        var remap = new Dictionary<(Part, int), int>();

                        for (int k = 0; k + 2 < indices.Length; k += 3)
                        {
                            int a = indices[k], b = indices[k + 1], c = indices[k + 2];
                            Vector3 centroid = (world[a] + world[b] + world[c]) / 3f;
                            Part part = wholeGun ? Part.Gun : IsTurret(centroid) ? Part.Turret : Part.Hull;
                            counts[(int)part]++;

                            if (!builders.TryGetValue((part, mat), out var bld))
                                builders[(part, mat)] = bld = new Builder();
                            bld.hasTangents &= hasT;
                            foreach (int src in new[] { a, b, c })
                            {
                                if (!remap.TryGetValue((part, src), out int dst))
                                {
                                    dst = bld.v.Count;
                                    remap[(part, src)] = dst;
                                    bld.v.Add(world[src]);
                                    bld.n.Add(hasN ? m.MultiplyVector(nor[src]).normalized : Vector3.up);
                                    Vector4 tt = hasT ? tan[src] : new Vector4(1, 0, 0, 1);
                                    Vector3 tw = m.MultiplyVector(tt).normalized;
                                    bld.t.Add(new Vector4(tw.x, tw.y, tw.z, tt.w));
                                    bld.uv.Add(hasUV ? uv0[src] : Vector2.zero);

                                    Vector3 w = world[src];
                                    if (part == Part.Gun)
                                    {
                                        gunMin = Vector3.Min(gunMin, w);
                                        gunMax = Vector3.Max(gunMax, w);
                                        if (mf.name == "Object_16") mantletRear = Mathf.Min(mantletRear, w.z);
                                    }
                                    else if (part == Part.Turret)
                                    {
                                        if (!hasTurret) { turretBounds = new Bounds(w, Vector3.zero); hasTurret = true; }
                                        else turretBounds.Encapsulate(w);
                                    }
                                }
                                bld.idx.Add(dst);
                            }
                        }
                        indices.Dispose();
                    }
                    stats.AppendLine($"{mf.name}: hull {counts[0]}, turret {counts[1]}, gun {counts[2]}");
                    pos.Dispose(); nor.Dispose(); tan.Dispose(); uv0.Dispose();
                }
            }
            Object.DestroyImmediate(inst);

            // Опорные точки: центр погона на крыше корпуса; цапфы пушки у задней кромки маски на оси ствола.
            Vector3 turretPivot = new Vector3(turretBounds.center.x, HullRoof, turretBounds.center.z);
            float barrelAxis = BarrelAxisHeight(builders, gunMin, gunMax);
            Vector3 gunPivot = new Vector3(0f, barrelAxis, mantletRear < 1e8f ? mantletRear : TurretFront - 0.6f);
            Vector3 hullPivot = new Vector3(0f, HullPivotHeight, 0f);

            // Сохранение: все меши — в один файл, иерархия — в префаб.
            AssetDatabase.DeleteAsset(MeshesPath);
            Mesh container = null;
            var root = new GameObject("T80");
            var hull = new GameObject("Hull").transform;
            hull.SetParent(root.transform, false);
            hull.localPosition = hullPivot;
            var turret = new GameObject("Turret").transform;
            turret.SetParent(hull, false);
            turret.localPosition = turretPivot - hullPivot;
            var gun = new GameObject("Gun").transform;
            gun.SetParent(turret, false);
            gun.localPosition = gunPivot - turretPivot;
            var muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(gun, false);
            muzzle.localPosition = new Vector3(0f, barrelAxis, gunMax.z) - gunPivot;

            int index = 0;
            var partMeshes = new Dictionary<Part, List<(Mesh mesh, Material mat)>>();
            foreach (var pair in builders)
            {
                Part part = pair.Key.Item1;
                Material mat = pair.Key.Item2;
                Builder b = pair.Value;
                Transform parent = part == Part.Gun ? gun : part == Part.Turret ? turret : hull;
                Vector3 offset = part == Part.Gun ? gunPivot : part == Part.Turret ? turretPivot : hullPivot;
                for (int i = 0; i < b.v.Count; i++) b.v[i] -= offset;

                var mesh = new Mesh { name = $"T80_{part}_{index++}" };
                if (b.v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(b.v);
                mesh.SetNormals(b.n);
                if (b.hasTangents) mesh.SetTangents(b.t);
                mesh.SetUVs(0, b.uv);
                mesh.SetTriangles(b.idx, 0);
                mesh.RecalculateBounds();
                if (!b.hasTangents) mesh.RecalculateTangents();
                mesh.UploadMeshData(false);

                if (!partMeshes.TryGetValue(part, out var list)) partMeshes[part] = list = new List<(Mesh, Material)>();
                list.Add((mesh, mat));
            }

            // Ради FPS: детали каждой части сливаются в один меш (подсетка на материал),
            // упрощаются, и к ним добавляется дальний LOD. Исходная сетка ~355 тыс. треугольников.
            var lod0 = new List<Renderer>();
            var lod1 = new List<Renderer>();
            int tris0 = 0, tris1 = 0, trisSource = 0;
            foreach (var pair in partMeshes)
            {
                Part part = pair.Key;
                Transform parent = part == Part.Gun ? gun : part == Part.Turret ? turret : hull;
                var combine = new CombineInstance[pair.Value.Count];
                var mats = new Material[pair.Value.Count];
                for (int i = 0; i < combine.Length; i++)
                {
                    combine[i] = new CombineInstance { mesh = pair.Value[i].mesh, transform = Matrix4x4.identity };
                    mats[i] = pair.Value[i].mat;
                }
                var merged = new Mesh { name = $"T80_{part}", indexFormat = IndexFormat.UInt32 };
                merged.CombineMeshes(combine, false, false);
                trisSource += TriangleCount(merged);

                Mesh near = LineOfFire.Core.MeshSimplifier.Simplify(merged, NearQuality, true, 0.04f);
                near.name = $"T80_{part}_LOD0";
                stats.AppendLine($"{part}: {LineOfFire.Core.MeshSimplifier.LastStats}");
                Mesh far = LineOfFire.Core.MeshSimplifier.Simplify(merged, FarQuality, false, 0.1f);
                far.name = $"T80_{part}_LOD1";
                tris0 += TriangleCount(near);
                tris1 += TriangleCount(far);
                foreach (Mesh m in new[] { near, far })
                {
                    m.UploadMeshData(false);
                    if (container == null) { AssetDatabase.CreateAsset(m, MeshesPath); container = m; }
                    else AssetDatabase.AddObjectToAsset(m, container);
                }
                lod0.Add(AddRenderer(parent, near, mats));
                lod1.Add(AddRenderer(parent, far, mats));
                Object.DestroyImmediate(merged);
                foreach (var pm in pair.Value) Object.DestroyImmediate(pm.mesh);
            }
            var lodGroup = root.AddComponent<LODGroup>();
            lodGroup.SetLODs(new[]
            {
                new LOD(0.12f, lod0.ToArray()),
                new LOD(0.006f, lod1.ToArray())
            });
            lodGroup.RecalculateBounds();
            stats.AppendLine($"Треугольники: было {trisSource}, LOD0 {tris0}, LOD1 {tris1}");
            AssetDatabase.SaveAssets();

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();

            Debug.Log($"[Line of Fire] Танк собран: {PrefabPath}. Погон {turretPivot}, цапфы {gunPivot}, " +
                      $"дуло z={gunMax.z:F2}, частей {builders.Count}.\n{stats}");
        }

        // Доля треугольников: ближний вид и дальний (на экране танк мельче 12% высоты).
        const float NearQuality = 0.1f;
        const float FarQuality = 0.02f;

        static Renderer AddRenderer(Transform parent, Mesh mesh, Material[] mats)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = mats;
            return r;
        }

        static int TriangleCount(Mesh m)
        {
            int n = 0;
            for (int i = 0; i < m.subMeshCount; i++) n += (int)m.GetIndexCount(i) / 3;
            return n;
        }

        static bool IsTurret(Vector3 p) =>
            p.y > HullRoof && Mathf.Abs(p.x) < TurretHalfWidth && p.z < TurretFront && p.z > TurretRear;

        /// <summary>Высота оси ствола: средняя высота вершин пушки впереди корпуса (только сам ствол).</summary>
        static float BarrelAxisHeight(Dictionary<(Part, Material), Builder> builders, Vector3 gunMin, Vector3 gunMax)
        {
            float zFrom = gunMax.z - 2.5f;
            double sum = 0; int count = 0;
            foreach (var pair in builders)
            {
                if (pair.Key.Item1 != Part.Gun) continue;
                foreach (var v in pair.Value.v)
                    if (v.z > zFrom) { sum += v.y; count++; }
            }
            return count > 0 ? (float)(sum / count) : (gunMin.y + gunMax.y) / 2f;
        }
    }
}
