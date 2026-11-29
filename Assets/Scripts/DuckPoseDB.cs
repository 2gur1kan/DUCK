using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// duruş (pose) veritabanı: her duruşun her durum için klip listesi (varyantlar) ve vücut ofseti
/// - duruş değişince aynı durumun o duruştaki klibi oynar (örn. "Üzgün" duruşta başı eğik idle)
/// - klip bulunmayan durum için DuckAnimator yedek zincirini kullanır (Throw > Fly > Idle gibi)
/// - Assets > Create > Duck > Pose DB ile oluşturulur, Duck/Humanoid Kurulum sihirbazı klipleri isimden doldurur
/// </summary>
[CreateAssetMenu(fileName = "DuckPoseDB", menuName = "Duck/Pose DB")]
public class DuckPoseDB : ScriptableObject
{
    [System.Serializable]
    public class ClipEntry
    {
        public DuckAnim anim = DuckAnim.Idle;
        public AnimationClip clip;
        public float speed = 1f;
        public bool loop = true;
        public DuckAnim next = DuckAnim.Idle; // tek seferlik klip bitince geçilecek durum
    }

    /// <summary>
    /// model uzayında derece cinsinden (pitch, yaw, roll) kemik ofsetleri, animasyonun üstüne eklenir
    /// </summary>
    [System.Serializable]
    public class Posture
    {
        public Vector3 head;
        public Vector3 chest;
        public Vector3 spine;
        public Vector3 hips;
    }

    [System.Serializable]
    public class Pose
    {
        public string name = "Normal";
        public List<ClipEntry> clips = new List<ClipEntry>();
        public Posture posture = new Posture();
    }

    public List<Pose> poses = new List<Pose> { new Pose() };

    // isim bulunamazsa ilk duruşa düşer
    public Pose Get(string name) => poses.Find(pp => pp.name == name) ?? (poses.Count > 0 ? poses[0] : null);
}
