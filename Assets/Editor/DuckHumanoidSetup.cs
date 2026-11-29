#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Duck > Humanoid Kurulum: modeli denetler, klasördeki klipleri isimlerinden durumlara eşleyip DuckPoseDB oluşturur,
/// modeli ve veritabanını sahnedeki DuckAvatar'a bağlar
/// - mevcut bir veritabanının üstüne yazmaz, her seferinde yeni dosya üretir (veri tekrar girmek pahalı)
/// </summary>
public class DuckHumanoidSetup : EditorWindow
{
    private const string OutFolder = "Assets/Duck";
    private const string HumanoidHelp = "1) Modeli içe aktar, Rig sekmesinde Animation Type = Humanoid yap.\n2) Animasyon FBX'lerini (Mixamo vb.) bir klasöre koy, hepsinde Rig = Humanoid.\n3) Aşağıya model ve klip klasörünü ver, \"Denetle\" ve \"Veritabanı oluştur\" de.\n4) \"Sahnedeki DuckAvatar'a bağla\" ile bitir. İstersen veritabanına yeni duruşlar (Pose) ekleyip klipleri elle değiştirebilirsin.";

    // klip adında geçen anahtar sözcükler, ilk eşleşen kazanır
    private static readonly (DuckAnim anim, string[] keys, bool loop)[] map =
    {
        (DuckAnim.Dance, new[] { "dance", "dancing", "hiphop", "samba", "groove" }, true),
        (DuckAnim.Land, new[] { "land" }, false),
        (DuckAnim.Pet, new[] { "pet", "pat", "happy", "love" }, false),
        (DuckAnim.Eat, new[] { "eat", "feed" }, false),
        (DuckAnim.Wave, new[] { "wave", "hello", "greet" }, false),
        (DuckAnim.Sleep, new[] { "sleep", "rest" }, true),
        (DuckAnim.Throw, new[] { "throw", "toss", "tumble" }, true),
        (DuckAnim.Held, new[] { "held", "hold", "drag", "hang", "carry" }, true),
        (DuckAnim.Talk, new[] { "talk", "speak", "chat", "explain" }, true),
        (DuckAnim.Fly, new[] { "fly", "fall", "jump", "glide", "float" }, true),
        (DuckAnim.Walk, new[] { "walk", "run", "jog" }, true),
        (DuckAnim.Idle, new[] { "idle", "stand", "breath" }, true)
    };

    private GameObject model;
    private DefaultAsset clipFolder;
    private DuckPoseDB db;
    private string poseName = "Normal";
    private string report = "";
    private Vector2 scroll;

    [MenuItem("Duck/Humanoid Kurulum")]
    private static void Open() => GetWindow<DuckHumanoidSetup>("Duck Humanoid");

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(HumanoidHelp, MessageType.Info);
        model = (GameObject)EditorGUILayout.ObjectField("Humanoid model", model, typeof(GameObject), false);
        clipFolder = (DefaultAsset)EditorGUILayout.ObjectField("Klip klasörü", clipFolder, typeof(DefaultAsset), false);
        poseName = EditorGUILayout.TextField("Duruş adı", poseName);
        db = (DuckPoseDB)EditorGUILayout.ObjectField("Veritabanı", db, typeof(DuckPoseDB), false);
        if (GUILayout.Button("Denetle")) Inspect();
        if (GUILayout.Button("Veritabanı oluştur (kliplerden)")) CreateDb();
        if (GUILayout.Button("Sahnedeki DuckAvatar'a bağla")) Bind();
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.TextArea(report, GUILayout.ExpandHeight(true));
        EditorGUILayout.EndScrollView();
    }

    ////////////////////// denetim

    /// <summary>
    /// modelde Humanoid Avatar, görüntüleyici ve blendshape sayısını raporlar (yüz animasyonları için)
    /// </summary>
    private void Inspect()
    {
        report = "";
        if (model == null)
        {
            report = "Model seçilmedi.";
            return;
        }
        Animator a = model.GetComponentInChildren<Animator>();
        bool human = a != null && a.avatar != null && a.avatar.isValid && a.avatar.isHuman;
        report += human ? "Humanoid Avatar: tamam\n" : "UYARI: Humanoid Avatar yok. Modelin Rig sekmesinde Animation Type = Humanoid yapıp Apply de.\n";
        SkinnedMeshRenderer[] sm = model.GetComponentsInChildren<SkinnedMeshRenderer>();
        report += "Skinned mesh sayısı: " + sm.Length + "\n";
        int shapes = sm.Where(ss => ss.sharedMesh != null).Sum(ss => ss.sharedMesh.blendShapeCount);
        report += "Blendshape sayısı: " + shapes + (shapes == 0 ? " (yüz ve ağız animasyonu için blendshape gerekecek)\n" : "\n");
    }

    ////////////////////// veritabanı

    private void CreateDb()
    {
        report = "";
        if (clipFolder == null)
        {
            report = "Klip klasörü seçilmedi.";
            return;
        }
        List<AnimationClip> clips = LoadClips(AssetDatabase.GetAssetPath(clipFolder));
        DuckPoseDB asset = CreateInstance<DuckPoseDB>();
        asset.poses[0].name = poseName;
        foreach (AnimationClip c in clips) report += AddClip(asset.poses[0], c);
        if (!AssetDatabase.IsValidFolder(OutFolder)) AssetDatabase.CreateFolder("Assets", "Duck");
        string path = AssetDatabase.GenerateUniqueAssetPath(OutFolder + "/DuckPoseDB.asset");
        AssetDatabase.CreateAsset(asset, path);
        AssetDatabase.SaveAssets();
        db = asset;
        report = "Oluşturuldu: " + path + "\n" + report;
    }

    // klasördeki (FBX içindekiler dahil) animasyon kliplerini toplar
    private List<AnimationClip> LoadClips(string folder)
    {
        List<AnimationClip> list = new List<AnimationClip>();
        foreach (string guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            list.AddRange(AssetDatabase.LoadAllAssetsAtPath(p).OfType<AnimationClip>().Where(cc => !cc.name.StartsWith("__preview__")));
        }
        return list.Distinct().ToList();
    }

    // klip adından durumu tahmin edip duruşa ekler, eşleşmezse rapora yazar
    private string AddClip(DuckPoseDB.Pose pose, AnimationClip c)
    {
        string n = c.name.ToLowerInvariant();
        foreach ((DuckAnim anim, string[] keys, bool loop) m in map)
        {
            if (!m.keys.Any(kk => n.Contains(kk))) continue;
            pose.clips.Add(new DuckPoseDB.ClipEntry { anim = m.anim, clip = c, loop = m.loop });
            return c.name + " > " + m.anim + (c.humanMotion ? "" : "  (UYARI: humanoid klip değil)") + "\n";
        }
        return c.name + " > eşleşmedi, veritabanına elle ekle\n";
    }

    ////////////////////// sahneye bağlama

    private void Bind()
    {
        DuckAvatar av = FindFirstObjectByType<DuckAvatar>();
        if (av == null)
        {
            report = "Sahnede DuckAvatar yok (DUCK nesnesinde olmalı).";
            return;
        }
        SerializedObject so = new SerializedObject(av);
        if (model != null) so.FindProperty("modelPrefab").objectReferenceValue = model;
        if (db != null) so.FindProperty("poseDB").objectReferenceValue = db;
        so.ApplyModifiedProperties();
        EditorSceneManager.MarkSceneDirty(av.gameObject.scene);
        report = "DuckAvatar'a bağlandı. Sahneyi kaydetmeyi unutma.";
    }
}
#endif
