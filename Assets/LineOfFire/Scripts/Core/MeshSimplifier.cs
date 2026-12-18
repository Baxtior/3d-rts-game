using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace LineOfFire.Core
{
    /// <summary>
    /// Упрощение сетки по квадрикам ошибки (Garland–Heckbert, итеративный вариант с порогом).
    ///
    /// Топология строится по позициям (швы UV и нормалей не считаются краями), а данные вершин
    /// (UV, нормали, касательные, веса костей) хранятся у углов треугольников. Ребро схлопывается
    /// в одну из двух вершин (half-edge collapse): углы убранной вершины получают данные оставшейся
    /// с той же стороны шва, поэтому текстура не "плывёт" и ничего не пересчитывается.
    /// Настоящие края (дыры, отдельные детали) по умолчанию не двигаются.
    /// </summary>
    public static class MeshSimplifier
    {
        /// <summary>Сводка последнего упрощения (для отладки).</summary>
        public static string LastStats;

        /// <summary>
        /// Новая сетка примерно с долей <paramref name="quality"/> треугольников (0..1).
        /// <paramref name="preserveBorders"/>: не двигать края (ближний LOD); false — сильнее, но возможны щели.
        /// </summary>
        /// <param name="minPartSize">Отдельные детали меньше этого размера (м) выбрасываются целиком:
        /// болты, заклёпки и прочее, что с расстояния всё равно не видно.</param>
        public static Mesh Simplify(Mesh source, float quality, bool preserveBorders = true, float minPartSize = 0f)
        {
            var s = new State(source);
            if (minPartSize > 0f) s.RemoveSmallParts(minPartSize);
            int target = Mathf.Max(4, Mathf.RoundToInt(s.TriangleCount * Mathf.Clamp01(quality)));
            s.Run(target, preserveBorders);
            Mesh mesh = s.Build(source.name + "_Simplified");
            LastStats += $", result tris {s.TriangleCount}";
            return mesh;
        }

        static readonly Dictionary<(Mesh, float), Mesh> cache = new Dictionary<(Mesh, float), Mesh>();

        /// <summary>
        /// Упростить все меши объекта (MeshFilter и SkinnedMeshRenderer) на месте. Одинаковые исходные
        /// меши упрощаются один раз. Меши меньше minTriangles не трогаются. Возвращает треугольники до и после.
        /// </summary>
        public static (int before, int after) SimplifyHierarchy(GameObject root, float quality, float minPartSize = 0f,
                                                               int minTriangles = 800)
        {
            int before = 0, after = 0;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                mf.sharedMesh = SimplifyCached(mf.sharedMesh, quality, minPartSize, minTriangles, ref before, ref after);
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                smr.sharedMesh = SimplifyCached(smr.sharedMesh, quality, minPartSize, minTriangles, ref before, ref after);
            return (before, after);
        }

        static Mesh SimplifyCached(Mesh mesh, float quality, float minPartSize, int minTriangles, ref int before, ref int after)
        {
            if (mesh == null) return null;
            int tris = Count(mesh);
            before += tris;
            if (tris < minTriangles || !mesh.isReadable) { after += tris; return mesh; }
            if (!cache.TryGetValue((mesh, quality), out Mesh result) || result == null)
            {
                result = Simplify(mesh, quality, true, minPartSize);
                cache[(mesh, quality)] = result;
            }
            after += Count(result);
            return result;
        }

        static int Count(Mesh m)
        {
            int n = 0;
            for (int i = 0; i < m.subMeshCount; i++) n += (int)m.GetIndexCount(i) / 3;
            return n;
        }

        struct SymMatrix
        {
            public double m0, m1, m2, m3, m4, m5, m6, m7, m8, m9;

            public static SymMatrix Plane(double a, double b, double c, double d) => new SymMatrix
            {
                m0 = a * a, m1 = a * b, m2 = a * c, m3 = a * d,
                m4 = b * b, m5 = b * c, m6 = b * d,
                m7 = c * c, m8 = c * d,
                m9 = d * d
            };

            public static SymMatrix operator +(SymMatrix a, SymMatrix b) => new SymMatrix
            {
                m0 = a.m0 + b.m0, m1 = a.m1 + b.m1, m2 = a.m2 + b.m2, m3 = a.m3 + b.m3, m4 = a.m4 + b.m4,
                m5 = a.m5 + b.m5, m6 = a.m6 + b.m6, m7 = a.m7 + b.m7, m8 = a.m8 + b.m8, m9 = a.m9 + b.m9
            };

            public static SymMatrix operator *(SymMatrix a, double k) => new SymMatrix
            {
                m0 = a.m0 * k, m1 = a.m1 * k, m2 = a.m2 * k, m3 = a.m3 * k, m4 = a.m4 * k,
                m5 = a.m5 * k, m6 = a.m6 * k, m7 = a.m7 * k, m8 = a.m8 * k, m9 = a.m9 * k
            };

            public double Error(Vector3 p)
            {
                double x = p.x, y = p.y, z = p.z;
                return m0 * x * x + 2 * m1 * x * y + 2 * m2 * x * z + 2 * m3 * x + m4 * y * y
                     + 2 * m5 * y * z + 2 * m6 * y + m7 * z * z + 2 * m8 * z + m9;
            }
        }

        struct Tri
        {
            public int v0, v1, v2;   // вершины топологии (по позиции)
            public int a0, a1, a2;   // данные углов (индексы исходных вершин)
            public int sub;
            public double e0, e1, e2, e3;
            public bool deleted, dirty;
            public Vector3 n;

            public int V(int i) => i == 0 ? v0 : i == 1 ? v1 : v2;
            public int A(int i) => i == 0 ? a0 : i == 1 ? a1 : a2;

            public void Set(int i, int v, int a)
            {
                if (i == 0) { v0 = v; a0 = a; }
                else if (i == 1) { v1 = v; a1 = a; }
                else { v2 = v; a2 = a; }
            }

            public double Err(int i) => i == 0 ? e0 : i == 1 ? e1 : e2;
        }

        struct Vert
        {
            public Vector3 p;
            public int tstart, tcount;
            public SymMatrix q;
            public bool border;
        }

        struct Ref
        {
            public int tid, tvertex;
        }

        class State
        {
            readonly Mesh src;
            Vert[] verts;
            readonly List<Tri> tris = new List<Tri>();
            readonly List<Ref> refs = new List<Ref>();
            readonly int subMeshCount;
            readonly Dictionary<int, int> cornerMap = new Dictionary<int, int>();

            public int TriangleCount
            {
                get
                {
                    int n = 0;
                    foreach (Tri t in tris) if (!t.deleted) n++;
                    return n;
                }
            }

            public State(Mesh mesh)
            {
                src = mesh;
                subMeshCount = mesh.subMeshCount;
                Vector3[] v = mesh.vertices;

                // Топология по позиции: швы UV и нормалей — не края.
                var map = new Dictionary<Vector3, int>(v.Length);
                var topo = new int[v.Length];
                var positions = new List<Vector3>(v.Length);
                for (int i = 0; i < v.Length; i++)
                {
                    if (!map.TryGetValue(v[i], out int id))
                    {
                        id = positions.Count;
                        positions.Add(v[i]);
                        map[v[i]] = id;
                    }
                    topo[i] = id;
                }
                verts = new Vert[positions.Count];
                for (int i = 0; i < verts.Length; i++) verts[i].p = positions[i];

                for (int s = 0; s < subMeshCount; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    int[] idx = mesh.GetTriangles(s);
                    for (int i = 0; i + 2 < idx.Length; i += 3)
                    {
                        int a = topo[idx[i]], b = topo[idx[i + 1]], c = topo[idx[i + 2]];
                        if (a == b || b == c || a == c) continue;
                        tris.Add(new Tri { v0 = a, v1 = b, v2 = c, a0 = idx[i], a1 = idx[i + 1], a2 = idx[i + 2], sub = s });
                    }
                }
            }

            /// <summary>Убрать связные куски сетки, которые целиком меньше size.</summary>
            public void RemoveSmallParts(float size)
            {
                var parent = new int[verts.Length];
                for (int i = 0; i < parent.Length; i++) parent[i] = i;
                int Find(int x)
                {
                    while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
                    return x;
                }
                foreach (Tri t in tris)
                {
                    int a = Find(t.v0), b = Find(t.v1), c = Find(t.v2);
                    parent[b] = a;
                    parent[Find(c)] = Find(a);
                }
                var bounds = new Dictionary<int, Bounds>();
                for (int i = 0; i < verts.Length; i++)
                {
                    int r = Find(i);
                    if (bounds.TryGetValue(r, out Bounds b)) { b.Encapsulate(verts[i].p); bounds[r] = b; }
                    else bounds[r] = new Bounds(verts[i].p, Vector3.zero);
                }
                int dst = 0;
                for (int i = 0; i < tris.Count; i++)
                {
                    Bounds b = bounds[Find(tris[i].v0)];
                    if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) < size) continue;
                    tris[dst++] = tris[i];
                }
                tris.RemoveRange(dst, tris.Count - dst);
            }

            public void Run(int target, bool preserveBorders)
            {
                int deletedTris = 0;
                int startCount = tris.Count;
                var deleted0 = new List<bool>();
                var deleted1 = new List<bool>();
                const double Aggressiveness = 7.0;

                for (int iteration = 0; iteration < 150; iteration++)
                {
                    if (startCount - deletedTris <= target) break;
                    if (iteration % 5 == 0) UpdateMesh(iteration);

                    for (int i = 0; i < tris.Count; i++)
                    {
                        Tri t = tris[i];
                        t.dirty = false;
                        tris[i] = t;
                    }

                    double threshold = 0.000000001 * Math.Pow(iteration + 3, Aggressiveness);

                    for (int i = 0; i < tris.Count; i++)
                    {
                        Tri t = tris[i];
                        if (t.e3 > threshold || t.deleted || t.dirty) continue;

                        for (int j = 0; j < 3; j++)
                        {
                            if (t.Err(j) > threshold) continue;
                            int ia = t.V(j), ib = t.V((j + 1) % 3);
                            Vert va = verts[ia], vb = verts[ib];
                            // Два края схлопываются только вдоль самого края: иначе тонкие детали "съедаются".
                            if (va.border && vb.border && (preserveBorders || !IsBoundaryEdge(ia, ib, va))) continue;

                            // Остаётся та вершина, где ошибка меньше; другая убирается.
                            // Внутренняя вершина всегда уходит на край, а не край внутрь.
                            SymMatrix q = va.q + vb.q;
                            bool keepA = va.border != vb.border ? va.border : q.Error(va.p) <= q.Error(vb.p);
                            int keep = keepA ? ia : ib, drop = keepA ? ib : ia;
                            Vert vk = verts[keep], vd = verts[drop];
                            Vector3 p = vk.p;

                            Resize(deleted0, vk.tcount);
                            Resize(deleted1, vd.tcount);
                            if (Flipped(p, drop, vk, deleted0)) continue;
                            if (Flipped(p, keep, vd, deleted1)) continue;

                            // Соответствие данных углов: в треугольниках с этим ребром угол убранной
                            // вершины переходит в угол оставшейся с той же стороны шва.
                            cornerMap.Clear();
                            for (int k = 0; k < vd.tcount; k++)
                            {
                                if (!deleted1[k]) continue;
                                Ref r = refs[vd.tstart + k];
                                Tri dt = tris[r.tid];
                                int kc = -1;
                                for (int c = 0; c < 3; c++) if (dt.V(c) == keep) kc = c;
                                if (kc >= 0) cornerMap[dt.A(r.tvertex)] = dt.A(kc);
                            }

                            vk.q = q;
                            verts[keep] = vk;
                            int tstart = refs.Count;
                            UpdateTriangles(keep, vk, deleted0, ref deletedTris, false);
                            UpdateTriangles(keep, vd, deleted1, ref deletedTris, true);
                            vk.tstart = tstart;
                            vk.tcount = refs.Count - tstart;
                            verts[keep] = vk;
                            break;
                        }
                        if (startCount - deletedTris <= target) break;
                    }
                }
                Compact();
            }

            bool IsBoundaryEdge(int a, int b, Vert va)
            {
                int shared = 0;
                for (int k = 0; k < va.tcount; k++)
                {
                    Tri t = tris[refs[va.tstart + k].tid];
                    if (t.deleted) continue;
                    if (t.v0 == b || t.v1 == b || t.v2 == b) shared++;
                }
                return shared == 1;
            }

            static void Resize(List<bool> list, int size)
            {
                while (list.Count < size) list.Add(false);
            }

            bool Flipped(Vector3 p, int other, Vert v, List<bool> deleted)
            {
                for (int k = 0; k < v.tcount; k++)
                {
                    Ref r = refs[v.tstart + k];
                    Tri t = tris[r.tid];
                    if (t.deleted) continue;
                    int s = r.tvertex;
                    int id1 = t.V((s + 1) % 3), id2 = t.V((s + 2) % 3);
                    if (id1 == other || id2 == other)
                    {
                        deleted[k] = true;
                        continue;
                    }
                    Vector3 d1 = (verts[id1].p - p).normalized;
                    Vector3 d2 = (verts[id2].p - p).normalized;
                    if (Mathf.Abs(Vector3.Dot(d1, d2)) > 0.999f) return true;
                    Vector3 n = Vector3.Cross(d1, d2).normalized;
                    deleted[k] = false;
                    if (Vector3.Dot(n, t.n) < 0.2f) return true;
                }
                return false;
            }

            void UpdateTriangles(int keep, Vert v, List<bool> deleted, ref int deletedTris, bool remapCorners)
            {
                for (int k = 0; k < v.tcount; k++)
                {
                    Ref r = refs[v.tstart + k];
                    Tri t = tris[r.tid];
                    if (t.deleted) continue;
                    if (deleted[k])
                    {
                        t.deleted = true;
                        tris[r.tid] = t;
                        deletedTris++;
                        continue;
                    }
                    int attr = t.A(r.tvertex);
                    if (remapCorners && cornerMap.TryGetValue(attr, out int mapped)) attr = mapped;
                    t.Set(r.tvertex, keep, attr);
                    t.dirty = true;
                    Vector3 p0 = verts[t.v0].p, p1 = verts[t.v1].p, p2 = verts[t.v2].p;
                    t.n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                    t.e0 = EdgeError(t.v0, t.v1);
                    t.e1 = EdgeError(t.v1, t.v2);
                    t.e2 = EdgeError(t.v2, t.v0);
                    t.e3 = Math.Min(t.e0, Math.Min(t.e1, t.e2));
                    tris[r.tid] = t;
                    refs.Add(r);
                }
            }

            double EdgeError(int a, int b)
            {
                SymMatrix q = verts[a].q + verts[b].q;
                return Math.Min(q.Error(verts[a].p), q.Error(verts[b].p));
            }

            void UpdateMesh(int iteration)
            {
                if (iteration > 0)
                {
                    int dst = 0;
                    for (int i = 0; i < tris.Count; i++)
                        if (!tris[i].deleted) tris[dst++] = tris[i];
                    tris.RemoveRange(dst, tris.Count - dst);
                }

                BuildRefs();

                if (iteration != 0) return;

                for (int i = 0; i < verts.Length; i++) verts[i].q = new SymMatrix();
                for (int i = 0; i < tris.Count; i++)
                {
                    Tri t = tris[i];
                    Vector3 p0 = verts[t.v0].p, p1 = verts[t.v1].p, p2 = verts[t.v2].p;
                    Vector3 n = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                    t.n = n;
                    tris[i] = t;
                    SymMatrix plane = SymMatrix.Plane(n.x, n.y, n.z, -Vector3.Dot(n, p0));
                    verts[t.v0].q = verts[t.v0].q + plane;
                    verts[t.v1].q = verts[t.v1].q + plane;
                    verts[t.v2].q = verts[t.v2].q + plane;
                }

                // Края: ребро, которое есть только у одного треугольника. Чтобы край при схлопывании
                // не "уезжал", к нему добавляется плоскость поперёк треугольника вдоль ребра.
                for (int i = 0; i < verts.Length; i++) verts[i].border = false;
                var count = new Dictionary<int, int>();
                for (int i = 0; i < verts.Length; i++)
                {
                    count.Clear();
                    Vert v = verts[i];
                    for (int k = 0; k < v.tcount; k++)
                    {
                        Tri t = tris[refs[v.tstart + k].tid];
                        for (int j = 0; j < 3; j++)
                        {
                            int id = t.V(j);
                            if (id == i) continue;
                            count.TryGetValue(id, out int c);
                            count[id] = c + 1;
                        }
                    }
                    foreach (var kv in count)
                    {
                        if (kv.Value != 1) continue;
                        verts[i].border = true;
                        verts[kv.Key].border = true;
                        if (kv.Key < i) continue; // плоскость края — один раз на ребро
                        Vector3 a = verts[i].p, b = verts[kv.Key].p;
                        Vector3 normal = Vector3.zero;
                        for (int k = 0; k < v.tcount; k++)
                        {
                            Tri t = tris[refs[v.tstart + k].tid];
                            if (t.v0 == kv.Key || t.v1 == kv.Key || t.v2 == kv.Key) { normal = t.n; break; }
                        }
                        Vector3 side = Vector3.Cross(b - a, normal).normalized;
                        if (side.sqrMagnitude < 0.5f) continue;
                        SymMatrix edgePlane = SymMatrix.Plane(side.x, side.y, side.z, -Vector3.Dot(side, a)) * 10.0;
                        verts[i].q = verts[i].q + edgePlane;
                        verts[kv.Key].q = verts[kv.Key].q + edgePlane;
                    }
                }

                for (int i = 0; i < tris.Count; i++)
                {
                    Tri t = tris[i];
                    t.e0 = EdgeError(t.v0, t.v1);
                    t.e1 = EdgeError(t.v1, t.v2);
                    t.e2 = EdgeError(t.v2, t.v0);
                    t.e3 = Math.Min(t.e0, Math.Min(t.e1, t.e2));
                    tris[i] = t;
                }

                int borders = 0;
                for (int i = 0; i < verts.Length; i++) if (verts[i].border) borders++;
                LastStats = $"source verts {src.vertexCount}, welded {verts.Length}, border {borders}, tris {tris.Count}";
            }

            void BuildRefs()
            {
                for (int i = 0; i < verts.Length; i++)
                {
                    verts[i].tstart = 0;
                    verts[i].tcount = 0;
                }
                for (int i = 0; i < tris.Count; i++)
                {
                    Tri t = tris[i];
                    verts[t.v0].tcount++;
                    verts[t.v1].tcount++;
                    verts[t.v2].tcount++;
                }
                int tstart = 0;
                for (int i = 0; i < verts.Length; i++)
                {
                    verts[i].tstart = tstart;
                    tstart += verts[i].tcount;
                    verts[i].tcount = 0;
                }
                refs.Clear();
                for (int i = 0; i < tstart; i++) refs.Add(default);
                for (int i = 0; i < tris.Count; i++)
                {
                    Tri t = tris[i];
                    for (int j = 0; j < 3; j++)
                    {
                        int vi = t.V(j);
                        Vert v = verts[vi];
                        refs[v.tstart + v.tcount] = new Ref { tid = i, tvertex = j };
                        verts[vi].tcount = v.tcount + 1;
                    }
                }
            }

            void Compact()
            {
                int dst = 0;
                for (int i = 0; i < tris.Count; i++)
                    if (!tris[i].deleted) tris[dst++] = tris[i];
                tris.RemoveRange(dst, tris.Count - dst);
            }

            /// <summary>Новая сетка: вершина = (позиция топологии, данные угла).</summary>
            public Mesh Build(string name)
            {
                Vector3[] sp = src.vertices;
                Vector3[] sn = src.normals;
                Vector4[] st = src.tangents;
                Vector2[] suv = src.uv;
                Vector2[] suv2 = src.uv2;
                Color[] sc = src.colors;
                BoneWeight[] sbw = src.boneWeights;

                var index = new Dictionary<long, int>();
                var vTopo = new List<int>();
                var vAttr = new List<int>();
                var lists = new List<int>[subMeshCount];
                for (int s = 0; s < subMeshCount; s++) lists[s] = new List<int>();
                foreach (Tri t in tris)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        long key = ((long)t.V(j) << 32) | (uint)t.A(j);
                        if (!index.TryGetValue(key, out int id))
                        {
                            id = vTopo.Count;
                            vTopo.Add(t.V(j));
                            vAttr.Add(t.A(j));
                            index[key] = id;
                        }
                        lists[t.sub].Add(id);
                    }
                }

                int n = vTopo.Count;
                var mesh = new Mesh { name = name, indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                var p = new Vector3[n];
                for (int i = 0; i < n; i++) p[i] = verts[vTopo[i]].p;
                mesh.vertices = p;
                if (sn.Length == sp.Length) mesh.normals = Pick(sn, vAttr);
                if (st.Length == sp.Length) mesh.tangents = Pick(st, vAttr);
                if (suv.Length == sp.Length) mesh.uv = Pick(suv, vAttr);
                if (suv2.Length == sp.Length) mesh.uv2 = Pick(suv2, vAttr);
                if (sc.Length == sp.Length) mesh.colors = Pick(sc, vAttr);
                if (sbw.Length == sp.Length)
                {
                    mesh.boneWeights = Pick(sbw, vAttr);
                    mesh.bindposes = src.bindposes;
                }
                mesh.subMeshCount = subMeshCount;
                for (int s = 0; s < subMeshCount; s++) mesh.SetTriangles(lists[s], s, false);
                mesh.RecalculateBounds();
                return mesh;
            }

            static T[] Pick<T>(T[] data, List<int> order)
            {
                var r = new T[order.Count];
                for (int i = 0; i < r.Length; i++) r[i] = data[order[i]];
                return r;
            }
        }
    }
}
