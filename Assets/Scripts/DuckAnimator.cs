using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// humanoid modelin animasyon motoru: animator controller olmadan, klipleri PlayableGraph ile çalıştırır
/// - iki yuvalı karışım: durum değişince eski klip solar, yenisi belirir
/// - tek seferlik klipler bitince Finished olayı çalışır (dinleyen yoksa klibin "next" durumuna geçer)
/// - aynı durumun birden çok klibi (varyant) varsa idle'da zaman zaman değişir
/// - aktif duruş (pose) çalışırken değiştirilebilir, klip bulunmayan durumlar yedek zincirine düşer
/// </summary>
public class DuckAnimator : MonoBehaviour
{
    [Header("Blend")]
    [SerializeField] private float fadeSec = .25f;
    [SerializeField] private float idleSwapMin = 6f; // idle varyantı değişme aralığı
    [SerializeField] private float idleSwapMax = 14f;
    [SerializeField] private float walkScaleMin = .5f; // yürüme hızına göre klip hızı sınırı
    [SerializeField] private float walkScaleMax = 2f;

    private const int SlotCount = 2;
    private const int FallbackDepth = 4;

    private Animator animator;
    private DuckPoseDB db;
    private DuckPoseDB.Pose pose;
    private PlayableGraph graph;
    private AnimationMixerPlayable mixer;
    private readonly AnimationClipPlayable[] slot = new AnimationClipPlayable[SlotCount];
    private int cur;
    private float fade = 1f;
    private float fadeLen;
    private DuckPoseDB.ClipEntry entry;
    private DuckAnim anim = DuckAnim.Idle;
    private bool finishedFlag;
    private float walkScale = 1f;
    private float danceScale = 1f;
    private float idleSwapAt;

    // tek seferlik klip bitince (loop olmayan)
    public event System.Action<DuckAnim> Finished;
    public event System.Action<DuckPoseDB.Pose> PoseChanged;

    public DuckAnim Current { get => anim; }
    public DuckPoseDB.Pose Pose { get => pose; }

    ////////////////////// kurulum

    /// <summary>
    /// graph'ı kurar ve animator'a bağlar; animator humanoid avatar taşımalı
    /// </summary>
    public void Init(Animator target, DuckPoseDB database, string poseName)
    {
        animator = target;
        db = database;
        animator.applyRootMotion = false; // hareketi CController'ın fiziği yapar
        graph = PlayableGraph.Create("DuckAnimator");
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        mixer = AnimationMixerPlayable.Create(graph, SlotCount);
        AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "Duck", animator);
        output.SetSourcePlayable(mixer);
        graph.Play();
        pose = db != null ? db.Get(poseName) : null;
        if (pose == null) Debug.LogWarning("DuckAnimator: duruş veritabanı boş, model hareketsiz kalacak");
    }

    private void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
    }

    ////////////////////// oynatma

    /// <summary>
    /// durumu oynatır; zaten o durumun döngüsü oynuyorsa dokunmaz, force ile varyantı yeniden seçer
    /// klip yoksa false döner
    /// </summary>
    public bool Play(DuckAnim next, float fadeOverride = -1f, bool force = false)
    {
        if (!graph.IsValid() || pose == null) return false;
        if (!force && next == anim && entry != null && entry.loop) return true;
        DuckPoseDB.ClipEntry e = Pick(next, force ? entry : null);
        if (e == null) return false;
        int to = (cur + 1) % SlotCount;
        Release(to);
        AnimationClipPlayable p = AnimationClipPlayable.Create(graph, e.clip);
        p.SetSpeed(e.speed * ScaleOf(next));
        graph.Connect(p, 0, mixer, to);
        bool first = !slot[cur].IsValid(); // ilk klipte karışacak eski klip yok
        slot[to] = p;
        cur = to;
        entry = e;
        anim = next;
        finishedFlag = false;
        fadeLen = fadeOverride >= 0f ? fadeOverride : fadeSec;
        fade = first ? 1f : 0f;
        idleSwapAt = Time.time + Random.Range(idleSwapMin, idleSwapMax);
        ApplyWeights();
        return true;
    }

    /// <summary>
    /// bu duruşta, yedek zincirine düşmeden, bu durum için klip var mı
    /// </summary>
    public bool Has(DuckAnim a) => pose != null && pose.clips.Exists(ee => ee.anim == a && ee.clip != null);

    /// <summary>
    /// duruşu değiştirir; aynı durum yeni duruşun klibiyle yeniden başlar
    /// </summary>
    public bool SetPose(string name)
    {
        if (db == null) return false;
        DuckPoseDB.Pose np = db.Get(name);
        if (np == null || np == pose) return false;
        pose = np;
        DuckAnim keep = anim;
        entry = null;
        Play(keep, -1f, true);
        PoseChanged?.Invoke(pose);
        return true;
    }

    // yürüme hızına göre yürüme klibinin oynatma hızı (1 = klibin kendi hızı)
    public void SetWalkSpeed(float scale)
    {
        walkScale = Mathf.Clamp(scale, walkScaleMin, walkScaleMax);
        RefreshSpeed(DuckAnim.Walk);
    }

    // müziğin temposuna göre dans klibinin oynatma hızı
    public void SetDanceSpeed(float scale)
    {
        danceScale = Mathf.Clamp(scale, walkScaleMin, walkScaleMax);
        RefreshSpeed(DuckAnim.Dance);
    }

    private float ScaleOf(DuckAnim a) => a == DuckAnim.Walk ? walkScale : a == DuckAnim.Dance ? danceScale : 1f;

    private void RefreshSpeed(DuckAnim a)
    {
        if (entry != null && anim == a && slot[cur].IsValid()) slot[cur].SetSpeed(entry.speed * ScaleOf(a));
    }

    ////////////////////// her kare

    private void Update()
    {
        if (!graph.IsValid() || entry == null) return;
        if (fade < 1f)
        {
            fade = Mathf.MoveTowards(fade, 1f, Time.deltaTime / Mathf.Max(fadeLen, Mathf.Epsilon));
            ApplyWeights();
            if (fade >= 1f) Release((cur + 1) % SlotCount);
        }
        AnimationClipPlayable p = slot[cur];
        double t = p.GetTime();
        float len = entry.clip.length;
        if (entry.loop)
        {
            if (!entry.clip.isLooping && t >= len) p.SetTime(t - len); // klip kendi başına döngülenmiyorsa elle sar
        }
        else if (!finishedFlag && t >= len - fadeLen)
        {
            Finish();
            return;
        }
        if (anim == DuckAnim.Idle && entry.loop && Time.time >= idleSwapAt) Play(DuckAnim.Idle, -1f, true);
    }

    private void Finish()
    {
        finishedFlag = true;
        if (Finished != null) Finished(anim);
        else Play(entry.next);
    }

    private void ApplyWeights()
    {
        mixer.SetInputWeight(cur, fade);
        int other = (cur + 1) % SlotCount;
        if (slot[other].IsValid()) mixer.SetInputWeight(other, 1f - fade);
    }

    private void Release(int i)
    {
        if (!slot[i].IsValid()) return;
        graph.Disconnect(mixer, i);
        slot[i].Destroy();
        slot[i] = default;
    }

    ////////////////////// klip seçimi

    /// <summary>
    /// durumun klibini seçer (birden çoksa rastgele, avoid hariç); yoksa yedek zincirinde ilerler
    /// </summary>
    private DuckPoseDB.ClipEntry Pick(DuckAnim a, DuckPoseDB.ClipEntry avoid)
    {
        for (int i = 0; i < FallbackDepth; i++)
        {
            DuckAnim cand = a;
            List<DuckPoseDB.ClipEntry> list = pose.clips.FindAll(ee => ee.anim == cand && ee.clip != null);
            if (list.Count > 1 && avoid != null) list.Remove(avoid);
            if (list.Count > 0) return list[Random.Range(0, list.Count)];
            a = Fallback(a);
        }
        return null;
    }

    private static DuckAnim Fallback(DuckAnim a)
    {
        if (a == DuckAnim.Throw) return DuckAnim.Fly;
        if (a == DuckAnim.Held) return DuckAnim.Fly;
        return DuckAnim.Idle;
    }
}
