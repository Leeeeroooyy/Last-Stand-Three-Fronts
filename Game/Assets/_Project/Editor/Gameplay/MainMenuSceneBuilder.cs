using System.Collections.Generic;
using System.Linq;
using LastStand.Abilities;
using LastStand.Core;
using LastStand.EditorTools.MapGeneration;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.UI;
using LastStand.Units;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Сцена стартового меню: диорама (герой у Ancient на площади базы, башни, лес в сумерках),
    /// медленно «дышащая» камера и интерфейс меню поверх. Пересоздаётся целиком при каждой сборке.
    /// </summary>
    public static class MainMenuSceneBuilder
    {
        public const string ScenePath = MapAssetFactory.ScenesDir + "/MainMenu.unity";
        private const string MaterialsDir = MapAssetFactory.GeneratedDir + "/Menu";

        private static readonly Color Night = new Color(0.035f, 0.045f, 0.1f);

        [MenuItem("Last Stand/Menu/Build Main Menu Scene", priority = 40)]
        public static void BuildMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Build(reopenMap: false);
        }

        public static void Build(bool reopenMap)
        {
            var menuPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{U.UiPrefabDir}/MainMenu.prefab");
            if (menuPrefab == null)
            {
                Debug.LogError("[Last Stand] Нет префаба меню — запустите Last Stand ▸ Gameplay ▸ Build All.");
                return;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SetupLighting();
            BuildCamera();
            BuildDiorama();

            var eventSystem = new GameObject("EventSystem");
            eventSystem.AddComponent<EventSystem>();
            eventSystem.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
            PrefabUtility.InstantiatePrefab(menuPrefab, scene);

            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterBuildScenes();
            Debug.Log($"[Last Stand] Стартовое меню собрано: {ScenePath}");

            if (reopenMap && AssetDatabase.LoadAssetAtPath<SceneAsset>(ThreeFrontsMapGenerator.ScenePath) != null)
                EditorSceneManager.OpenScene(ThreeFrontsMapGenerator.ScenePath, OpenSceneMode.Single);
        }

        /// <summary>Порядок сцен в сборке: меню (запускается первым), затем карта.</summary>
        public static void RegisterBuildScenes()
        {
            var list = new List<EditorBuildSettingsScene>();
            foreach (string path in new[] { ScenePath, ThreeFrontsMapGenerator.ScenePath })
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
                    list.Add(new EditorBuildSettingsScene(path, true));
            foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
                if (list.All(x => x.path != s.path))
                    list.Add(s);
            EditorBuildSettings.scenes = list.ToArray();
        }

        // ---------- Свет и камера ----------

        private static void SetupLighting()
        {
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.34f, 0.38f, 0.56f);
            RenderSettings.ambientEquatorColor = new Color(0.2f, 0.2f, 0.28f);
            RenderSettings.ambientGroundColor = new Color(0.08f, 0.07f, 0.08f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Night;
            RenderSettings.fogStartDistance = 16f;
            RenderSettings.fogEndDistance = 62f;

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.84f, 0.62f);
            sun.intensity = 1.45f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(30f, -38f, 0f);

            // Холодный контровой свет со стороны Dusk — силуэт героя на фоне сумерек.
            var rim = new GameObject("Rim Light").AddComponent<Light>();
            rim.type = LightType.Point;
            rim.color = new Color(0.62f, 0.48f, 1f);
            rim.intensity = 4f;
            rim.range = 9f;
            rim.transform.position = new Vector3(1.2f, 2.6f, 2.4f);
        }

        private static void BuildCamera()
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Night;
            cam.fieldOfView = 34f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 120f;
            go.AddComponent<AudioListener>();
            go.transform.position = new Vector3(3.2f, 2.5f, -10.2f);
            var lookAt = new Vector3(-2.4f, 1.9f, 0f);
            go.transform.LookAt(lookAt);
            var drift = go.AddComponent<MenuCameraDrift>();
            var so = new SerializedObject(drift);
            so.FindProperty("lookAt").vector3Value = lookAt;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------- Диорама ----------

        private static void BuildDiorama()
        {
            var world = new GameObject("--- Diorama ---").transform;

            // Площадь базы: каменные плиты карты.
            MapAssetFactory.EnsureFolder(MaterialsDir);
            var groundMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "M_Menu_Ground" };
            groundMat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{MapAssetFactory.TexturesDir}/T_BaseStone.png"));
            groundMat.SetTextureScale("_BaseMap", new Vector2(18f, 18f));
            groundMat.SetColor("_BaseColor", new Color(0.78f, 0.76f, 0.72f));
            groundMat.SetFloat("_Smoothness", 0.12f);
            groundMat = MapAssetFactory.SaveOrReplace(groundMat, $"{MaterialsDir}/M_Menu_Ground.mat");
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(world, false);
            ground.transform.localScale = new Vector3(14f, 1f, 14f);
            Object.DestroyImmediate(ground.GetComponent<Collider>());
            ground.GetComponent<MeshRenderer>().sharedMaterial = groundMat;

            // Постройки и деревья — те же префабы, что на карте.
            Place(world, "Ancient_Dawn", new Vector3(-5.2f, 0f, 9f), 25f);
            Place(world, "Tower_Dawn", new Vector3(5.8f, 0f, 6.5f), -20f);
            Place(world, "Barracks_Melee_Dawn", new Vector3(-13f, 0f, 14f), 40f);
            Place(world, "Tower_Dusk", new Vector3(17f, 0f, 36f), 0f);

            var rng = new System.Random(7);
            float R() => (float)rng.NextDouble();
            for (int i = 0; i < 26; i++)
            {
                bool dusk = i >= 16;
                Vector3 p = dusk
                    ? new Vector3(Mathf.Lerp(9f, 28f, R()), 0f, Mathf.Lerp(26f, 44f, R()))
                    : new Vector3(Mathf.Lerp(-22f, 14f, R()), 0f, Mathf.Lerp(15f, 26f, R()));
                if (!dusk && Mathf.Abs(p.x + 5f) < 5f && p.z < 18f) continue; // не закрываем Ancient
                string[] names = { "Tree_Pine_A", "Tree_Pine_B", "Tree_Pine_C", "Tree_Round_A" };
                GameObject tree = Place(world, $"Trees/{names[rng.Next(names.Length)]}_{(dusk ? "Dusk" : "Dawn")}", p, R() * 360f);
                if (tree != null) tree.transform.localScale = Vector3.one * Mathf.Lerp(1f, 1.4f, R());
            }

            BuildHero(world);
        }

        private static GameObject Place(Transform parent, string prefabName, Vector3 position, float yaw)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{MapAssetFactory.PrefabsDir}/{prefabName}.prefab");
            if (prefab == null)
                return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            return go;
        }

        /// <summary>Герой из префаба игры, но только визуал: игровые компоненты снимаются, аниматор остаётся.</summary>
        private static void BuildHero(Transform parent)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{U.UnitsPrefabDir}/Hero_SunWarden.prefab");
            if (prefab == null)
                return;
            var hero = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            PrefabUtility.UnpackPrefabInstance(hero, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            hero.name = "Hero (menu)";
            hero.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 196f, 0f));

            // Порядок важен: сначала компоненты, которые требуют другие (RequireComponent).
            System.Type[] strip =
            {
                typeof(Hero), typeof(HeroController), typeof(HeroAbilities), typeof(UnitAnimator), typeof(UnitAttack),
                typeof(UnitDeathHandler), typeof(UnitMotor), typeof(NavMeshAgent), typeof(Unit)
            };
            foreach (System.Type t in strip)
                foreach (Component c in hero.GetComponents(t))
                    Object.DestroyImmediate(c);
            Transform ring = hero.transform.Find(UnitBounds.SelectionRingName);
            if (ring != null)
                Object.DestroyImmediate(ring.gameObject);

            foreach (Animator a in hero.GetComponentsInChildren<Animator>())
                a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }
    }
}
