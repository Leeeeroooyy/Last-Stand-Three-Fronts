using System.Collections.Generic;
using UnityEngine;

namespace LastStand.Core
{
    /// <summary>
    /// Габариты модели юнита по её мешам — основа хитбокса для выбора мышью.
    /// Считается в локальных координатах юнита, поэтому работает при любом масштабе и повороте
    /// и подстраивается под новую модель художника без ручной настройки.
    /// </summary>
    public static class UnitBounds
    {
        /// <summary>Объекты с таким именем не считаются частью модели (кольцо выделения на земле).</summary>
        public const string SelectionRingName = "SelectionRing";

        private static readonly List<Renderer> renderers = new List<Renderer>(16);
        private static Mesh bakeMesh;

        public static Bounds Measure(Transform root, float fallbackRadius, float fallbackHeight)
        {
            root.GetComponentsInChildren(false, renderers);
            Matrix4x4 toRoot = root.worldToLocalMatrix;
            bool any = false;
            Bounds result = default;

            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                // Только геометрия модели: без частиц, трейлов, колец выделения и прикреплённых эффектов из пула.
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer))
                    continue;
                if (r.gameObject.name == SelectionRingName || r.GetComponentInParent<PooledObject>(true) != null)
                    continue;

                Bounds local;
                if (r is SkinnedMeshRenderer skinned)
                {
                    // Границы скин-меша хранятся для T-позы — меряем текущую позу (руки вдоль тела, а не в стороны).
                    if (bakeMesh == null) bakeMesh = new Mesh { name = "UnitBounds.Bake" };
                    skinned.BakeMesh(bakeMesh, false);
                    local = bakeMesh.bounds;
                }
                else
                    local = r.localBounds;
                Matrix4x4 m = toRoot * r.localToWorldMatrix;
                Vector3 c = local.center, e = local.extents;
                for (int k = 0; k < 8; k++)
                {
                    var corner = new Vector3(
                        c.x + ((k & 1) == 0 ? -e.x : e.x),
                        c.y + ((k & 2) == 0 ? -e.y : e.y),
                        c.z + ((k & 4) == 0 ? -e.z : e.z));
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (!any)
                    {
                        result = new Bounds(p, Vector3.zero);
                        any = true;
                    }
                    else
                        result.Encapsulate(p);
                }
            }
            renderers.Clear();

            if (any)
                return result;
            // Модели нет — цилиндр по радиусу тела и высоте полоски здоровья.
            float h = Mathf.Max(1f, fallbackHeight * 0.8f);
            return new Bounds(new Vector3(0f, h * 0.5f, 0f), new Vector3(fallbackRadius * 2f, h, fallbackRadius * 2f));
        }
    }
}
