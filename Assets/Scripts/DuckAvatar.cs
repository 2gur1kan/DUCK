using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// duck'ın 3D humanoid görünümü: modeli kurar, boyutlar, yüzünü çevirir, durumlara göre animasyon seçtirir
/// - modelPrefab boşsa hiçbir şey yapmaz, sprite görünüm aynen kalır (mevcut sistem bozulmaz)
/// - fizik ve hareket yine CController'da (2D), bu sınıf yalnızca görünümü sürer
/// - duruş (pose) animasyon setini, ayrıca kemik ofsetleri (posture) ve fareye bakış animasyonun üstüne eklenir
/// - model: Humanoid Avatar'lı bir prefab; Duck/Humanoid Kurulum sihirbazı doğrulama ve bağlamayı yapar
/// </summary>
public class DuckAvatar : MonoBehaviour
{
    [Header("Req :")]
    [SerializeField] private GameObject modelPrefab; // humanoid model, boşsa sprite görünüm
    [SerializeField] private DuckPoseDB poseDB;
    [SerializeField] private SpriteRenderer[] sprites; // humanoid açıkken gizlenir, boşsa çocuklarda aranır
    [SerializeField] private BoxCollider2D grabCollider; // model boyuna uydurulur, boşsa çocuklarda aranır

    [Header("Model")]
    [SerializeField] private float targetHeight = 2f; // modelin dünya birimi cinsinden boyu
    [SerializeField] private Vector3 modelOffset; // ayak noktası duck kökünden ne kadar kayık
    [SerializeField] private bool fitColliderFlag = true;
    [SerializeField] private float colliderPad = .1f;

    [Header("Facing")]
    [SerializeField] private float sideYaw = 90f; // ekranın sağına bakmak için y dönüşü
    [SerializeField] private float cameraYaw = 180f; // kameraya bakmak için y dönüşü
    [SerializeField] private float turnSpeed = 540f; // derece / sn
    [SerializeField] private bool faceCameraFlag = true; // boştayken ve konuşurken kameraya dön
    [SerializeField] private float idleFaceDelay = 2f;

    [Header("Look")]
    [SerializeField] private bool lookFlag = true;
    [SerializeField, Range(0f, 1f)] private float lookWeight = .7f;
    [SerializeField, Range(0f, 1f)] private float chestFollow = .3f;
    [SerializeField] private float lookMaxYaw = 55f;
    [SerializeField] private float lookMaxPitch = 30f;
    [SerializeField] private float lookSmooth = 8f;
    [SerializeField] private float lookDepth = 4f; // bakılan noktanın kameraya doğru uzaklığı
    [SerializeField] private float postureSmooth = 5f;

    [Header("Motion")]
    [SerializeField] private float refWalkSpeed = 3f; // yürüme klibinin 1x hızına denk gelen hız
    [SerializeField] private bool landFlag = true;

    [Header("Dance")]
    [SerializeField] private float danceBlendSec = .4f;
    [SerializeField, Range(0f, 1f)] private float minIntensity = .35f; // müzik şiddeti düşükken bile dans genliği
    [SerializeField] private float defaultBpm = 110f; // müzik çalar yokken tempo
    [SerializeField] private float refDanceBpm = 120f; // dans klibinin 1x hızına denk gelen tempo
    [SerializeField] private float spriteBob = .25f; // sprite dansı: zıplama, sallanma (derece), sıkışma
    [SerializeField] private float spriteSway = 8f;
    [SerializeField] private float spriteSquash = .12f;
    [SerializeField] private float danceRoll = 8f; // humanoid yedek dans (klip yoksa): kalça yalpası, gövde dönüşü, baş sallama, hop
    [SerializeField] private float danceTwist = 10f;
    [SerializeField] private float danceNod = 12f;
    [SerializeField] private float danceBob = .12f;

    [Header("Poke")]
    [SerializeField] private float pokeDecay = 3f;
    [SerializeField] private float pokeBob = .15f;
    [SerializeField] private float pokeSquash = .2f;
    [SerializeField] private float pokeNod = 15f;

    [Header("Portrait")]
    [SerializeField] private int portraitLayer = 31; // portre kamerası yalnızca bu katmanı çizer

    [Header("Light")]
    [SerializeField] private bool addLightFlag = true; // sahnede ışık yoksa ekler
    [SerializeField] private float lightIntensity = 1.1f;
    [SerializeField] private Vector3 lightEuler = new Vector3(40f, -30f, 0f);

    private Transform pivot;
    private GameObject model;
    private Animator modelAnimator;
    private DuckAnimator animator;
    private Camera cam;
    private Transform bHips;
    private Transform bSpine;
    private Transform bChest;
    private Transform bHead;
    private Vector2 colSize;
    private Vector2 colOffset;
    private bool colSaved;
    private bool activeFlag;
    private bool oneShotFlag;
    private DuckAnim baseState = DuckAnim.Idle;
    private float yaw;
    private float targetYaw;
    private float idleTimer;
    private Vector3 lookEuler;
    private CController duck;
    private Transform spriteT;
    private Vector3 spriteBasePos;
    private Vector3 spriteBaseScale;
    private Quaternion spriteBaseRot;
    private bool spriteTouched;
    private float danceBlend;
    private float pokeImpulse;
    private float phase;
    private float pulse;
    private float level = 1f;

    private const float SquashSideRatio = .5f; // sıkışırken yanlara genişleme oranı
    private const float TwistHipsRatio = .5f;
    private const float RollHeadRatio = .5f;
    private readonly DuckPoseDB.Posture postureCur = new DuckPoseDB.Posture();

    public bool Active { get => activeFlag; }
    public bool HasModel { get => modelPrefab != null; }

    // kurulmuş 3D model (yüz sistemi blendshape'leri buradan bağlar), yoksa null
    public GameObject Model { get => model; }
    public int PortraitLayer { get => portraitLayer; }
    public float ModelHeight { get => targetHeight; }

    // modelin ayak noktası (dans zıplaması hariç)
    public Vector3 FeetPosition { get => transform.TransformPoint(modelOffset); }

    // sprite görünümde gerçek sprite (portre bunu kopyalar)
    public SpriteRenderer LiveSprite
    {
        get
        {
            if (sprites == null) return null;
            foreach (SpriteRenderer sr in sprites) if (sr != null && sr.sprite != null) return sr;
            return null;
        }
    }

    public List<string> PoseNames
    {
        get
        {
            List<string> gg = new List<string>();
            if (poseDB != null) foreach (DuckPoseDB.Pose pp in poseDB.poses) gg.Add(pp.name);
            return gg;
        }
    }

    ////////////////////// unity fonksiyonları

    private void Start()
    {
        cam = Camera.main;
        if (sprites == null || sprites.Length == 0) sprites = GetComponentsInChildren<SpriteRenderer>(true);
        if (grabCollider == null) grabCollider = GetComponentInChildren<BoxCollider2D>();
        duck = GetComponent<CController>();
        if (sprites.Length > 0 && sprites[0] != null)
        {
            spriteT = sprites[0].transform;
            spriteBasePos = spriteT.localPosition;
            spriteBaseScale = spriteT.localScale;
            spriteBaseRot = spriteT.localRotation;
        }
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed += ApplySettings;
        ApplySettings();
    }

    private void OnDestroy()
    {
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed -= ApplySettings;
    }

    /// <summary>
    /// oyun içi ayarlara göre görünümü (sprite / 3D), duruşu ve fareye bakışı uygular
    /// </summary>
    private void ApplySettings()
    {
        DuckSettings.Data d = DuckSettings.Instance != null ? DuckSettings.Instance.Value : null;
        bool want = modelPrefab != null && (d == null || d.avatarMode == 1);
        if (d != null) lookFlag = d.lookFlag;
        if (want && model == null) Build();
        SetVisual(want && model != null);
        if (animator != null && d != null && !d.autoPoseFlag && !string.IsNullOrEmpty(d.poseName)) animator.SetPose(d.poseName); // otomatik duruş açıkken ruh hali seçer
    }

    ////////////////////// kurulum

    /// <summary>
    /// modeli duck'ın altında kurar: ayak noktası pivot'ta olacak şekilde boyutlandırır, animatörü bağlar
    /// </summary>
    private void Build()
    {
        pivot = new GameObject("DuckModelPivot").transform;
        pivot.SetParent(transform, false);
        model = Instantiate(modelPrefab, pivot);
        SetLayer(model.transform, portraitLayer);
        modelAnimator = model.GetComponentInChildren<Animator>();
        if (modelAnimator == null) modelAnimator = model.AddComponent<Animator>();
        if (modelAnimator.avatar == null || !modelAnimator.avatar.isHuman) Debug.LogWarning("DuckAvatar: model Humanoid Avatar taşımıyor, klipler uygulanmayabilir");
        animator = modelAnimator.gameObject.AddComponent<DuckAnimator>();
        string pose = DuckSettings.Instance != null ? DuckSettings.Instance.Value.poseName : "";
        animator.Init(modelAnimator, poseDB, pose);
        animator.Finished += OnFinished;
        bHips = modelAnimator.GetBoneTransform(HumanBodyBones.Hips);
        bSpine = modelAnimator.GetBoneTransform(HumanBodyBones.Spine);
        bChest = modelAnimator.GetBoneTransform(HumanBodyBones.Chest);
        bHead = modelAnimator.GetBoneTransform(HumanBodyBones.Head);
        yaw = cameraYaw;
        targetYaw = cameraYaw;
        Place();
        EnsureLight();
        animator.Play(baseState);
    }

    private void SetLayer(Transform t, int layer)
    {
        t.gameObject.layer = layer;
        foreach (Transform c in t) SetLayer(c, layer);
    }

    private void Place()
    {
        pivot.localPosition = modelOffset;
        pivot.localRotation = Quaternion.identity;
        Vector3 baseScale = model.transform.localScale;
        Bounds b = Measure();
        model.transform.localScale = baseScale * (targetHeight / Mathf.Max(b.size.y, Mathf.Epsilon));
        b = Measure();
        model.transform.position += pivot.position - new Vector3(b.center.x, b.min.y, b.center.z); // alt orta nokta pivot'a gelsin
        FitCollider(Measure());
    }

    private Bounds Measure()
    {
        Renderer[] rs = model.GetComponentsInChildren<Renderer>();
        Bounds b = rs.Length > 0 ? rs[0].bounds : new Bounds(model.transform.position, Vector3.one);
        foreach (Renderer rr in rs) b.Encapsulate(rr.bounds);
        return b;
    }

    // tutma alanı model boyuna uyar, sprite'a dönülünce eski boyuta döner
    private void FitCollider(Bounds b)
    {
        if (!fitColliderFlag || grabCollider == null) return;
        if (!colSaved)
        {
            colSize = grabCollider.size;
            colOffset = grabCollider.offset;
            colSaved = true;
        }
        b.Expand(colliderPad * 2f);
        Transform t = grabCollider.transform;
        Vector2 lo = t.InverseTransformPoint(new Vector3(b.min.x, b.min.y, t.position.z));
        Vector2 hi = t.InverseTransformPoint(new Vector3(b.max.x, b.max.y, t.position.z));
        grabCollider.size = new Vector2(Mathf.Abs(hi.x - lo.x), Mathf.Abs(hi.y - lo.y));
        grabCollider.offset = (lo + hi) / 2f;
    }

    private void EnsureLight()
    {
        if (!addLightFlag || FindFirstObjectByType<Light>() != null) return;
        Light gg = new GameObject("DuckLight").AddComponent<Light>();
        gg.type = LightType.Directional;
        gg.intensity = lightIntensity;
        gg.transform.rotation = Quaternion.Euler(lightEuler);
    }

    /// <summary>
    /// 3D görünümü açar (sprite gizlenir) ya da kapatır (sprite döner, tutma alanı eski boyuna gelir)
    /// </summary>
    private void SetVisual(bool on)
    {
        if (on == activeFlag && (pivot == null || pivot.gameObject.activeSelf == on)) return;
        activeFlag = on;
        foreach (SpriteRenderer sr in sprites) if (sr != null) sr.enabled = !on;
        if (pivot != null) pivot.gameObject.SetActive(on);
        if (on)
        {
            Vector3 s = transform.localScale;
            s.x = Mathf.Abs(s.x); // 3D model aynalanmasın, yön y dönüşüyle verilir
            transform.localScale = s;
            FitCollider(Measure());
            animator.Play(baseState, 0f, true);
        }
        else if (colSaved && grabCollider != null)
        {
            grabCollider.size = colSize;
            grabCollider.offset = colOffset;
        }
    }

    ////////////////////// durum ve etkileşim

    /// <summary>
    /// CController'ın her kare bildirdiği durum: animasyon seçilir, yürüme hızı klibe yansır
    /// havadan yere inişte Land klibi varsa bir kez oynar
    /// </summary>
    public void SetState(DuckAnim a, float speed)
    {
        if (!activeFlag || animator == null) return;
        DuckAnim prev = baseState;
        baseState = a;
        animator.SetWalkSpeed(speed / Mathf.Max(refWalkSpeed, Mathf.Epsilon));
        animator.SetDanceSpeed(DuckMusic.Instance != null ? DuckMusic.Instance.Bpm / Mathf.Max(refDanceBpm, Mathf.Epsilon) : 1f);
        if (oneShotFlag && !Interrupts(a)) return;
        if (landFlag && prev != a && IsAir(prev) && !IsAir(a) && a != DuckAnim.Talk && animator.Has(DuckAnim.Land))
        {
            PlayOneShot(DuckAnim.Land);
            return;
        }
        oneShotFlag = false;
        animator.Play(a);
    }

    /// <summary>
    /// tek seferlik klip (Pet, Eat, Wave, Land...) oynatır, bitince duruma döner; klip yoksa false
    /// </summary>
    public bool PlayOneShot(DuckAnim a)
    {
        if (!activeFlag || animator == null || !animator.Has(a)) return false;
        oneShotFlag = true;
        return animator.Play(a, -1f, true);
    }

    private bool IsAir(DuckAnim a) => a == DuckAnim.Fly || a == DuckAnim.Throw || a == DuckAnim.Held;

    // havaya çıkma ya da tutulma tek seferlik klibi keser
    private bool Interrupts(DuckAnim a) => a == DuckAnim.Held || a == DuckAnim.Throw || a == DuckAnim.Fly;

    private void OnFinished(DuckAnim a)
    {
        oneShotFlag = false;
        animator.Play(baseState);
    }

    /// <summary>
    /// duruşu adıyla değiştirir (ruh hali bunu kullanır); model ya da duruş yoksa false
    /// </summary>
    public bool SetPose(string name) => animator != null && animator.SetPose(name);

    public void Face(bool right) => targetYaw = right ? sideYaw : -sideYaw;

    /// <summary>
    /// tıklama / okşama tepkisi: Pet klibi varsa oynar, yoksa kısa bir zıplama ve sıkışma (sprite) ya da baş eğme (humanoid)
    /// </summary>
    public void Poke()
    {
        if (activeFlag && PlayOneShot(DuckAnim.Pet)) return;
        pokeImpulse = 1f;
    }

    ////////////////////// her kare (animasyon değerlendirmesinden sonra)

    private void LateUpdate()
    {
        UpdateDance();
        if (activeFlag && model != null)
        {
            UpdateFacing();
            ApplyPosture();
            return;
        }
        ApplySpriteDance();
    }

    /// <summary>
    /// dans karışımı (yumuşak giriş-çıkış), faz, nabız ve şiddet; müzik çalar yoksa sabit tempo
    /// </summary>
    private void UpdateDance()
    {
        bool dancing = duck != null && duck.Dancing;
        danceBlend = Mathf.MoveTowards(danceBlend, dancing ? 1f : 0f, Time.deltaTime / Mathf.Max(danceBlendSec, Mathf.Epsilon));
        pokeImpulse = Mathf.MoveTowards(pokeImpulse, 0f, pokeDecay * Time.deltaTime);
        DuckMusic m = DuckMusic.Instance;
        phase = m != null ? m.Phase : Time.time * defaultBpm / 60f;
        pulse = m != null ? m.Pulse : 0f;
        level = m != null ? Mathf.Lerp(minIntensity, 1f, m.Level) : 1f;
    }

    /// <summary>
    /// sprite görünümde dans ve okşama: sprite'ın yerel konumu, açısı ve ölçeği vuruşa göre oynatılır
    /// </summary>
    private void ApplySpriteDance()
    {
        if (spriteT == null) return;
        if (danceBlend <= 0f && pokeImpulse <= 0f)
        {
            if (!spriteTouched) return;
            spriteTouched = false;
            spriteT.localPosition = spriteBasePos;
            spriteT.localRotation = spriteBaseRot;
            spriteT.localScale = spriteBaseScale;
            return;
        }
        spriteTouched = true;
        float s = Mathf.Sin(phase * Mathf.PI);
        float amt = danceBlend * level;
        float sq = pulse * spriteSquash * amt + pokeImpulse * pokeSquash;
        spriteT.localPosition = spriteBasePos + Vector3.up * (Mathf.Abs(s) * spriteBob * amt + pokeImpulse * pokeBob);
        spriteT.localRotation = spriteBaseRot * Quaternion.Euler(0f, 0f, s * spriteSway * amt);
        spriteT.localScale = Vector3.Scale(spriteBaseScale, new Vector3(1f - sq * SquashSideRatio, 1f + sq, 1f));
    }

    // yürürken yöne, boştayken ve konuşurken kameraya döner
    private void UpdateFacing()
    {
        idleTimer = baseState == DuckAnim.Idle ? idleTimer + Time.deltaTime : 0f;
        bool toCam = faceCameraFlag && (baseState == DuckAnim.Talk || oneShotFlag || idleTimer > idleFaceDelay);
        yaw = Mathf.MoveTowardsAngle(yaw, toCam ? cameraYaw : targetYaw, turnSpeed * Time.deltaTime);
        pivot.localRotation = Quaternion.Euler(0f, yaw, 0f);
    }

    /// <summary>
    /// duruşun kemik ofsetleri, fareye bakış, okşama tepkisi ve (dans klibi yoksa) yedek dans, animasyonun üstüne model uzayında eklenir
    /// </summary>
    private void ApplyPosture()
    {
        DuckPoseDB.Posture goal = animator.Pose != null ? animator.Pose.posture : null;
        float k = 1f - Mathf.Exp(-postureSmooth * Time.deltaTime);
        postureCur.hips = Vector3.Lerp(postureCur.hips, goal != null ? goal.hips : Vector3.zero, k);
        postureCur.spine = Vector3.Lerp(postureCur.spine, goal != null ? goal.spine : Vector3.zero, k);
        postureCur.chest = Vector3.Lerp(postureCur.chest, goal != null ? goal.chest : Vector3.zero, k);
        postureCur.head = Vector3.Lerp(postureCur.head, goal != null ? goal.head : Vector3.zero, k);
        Vector3 hips = postureCur.hips;
        Vector3 spine = postureCur.spine;
        Vector3 head = postureCur.head + new Vector3(pokeImpulse * pokeNod, 0f, 0f);
        float bob = pokeImpulse * pokeBob;
        if (danceBlend > 0f && !animator.Has(DuckAnim.Dance))
        {
            float s = Mathf.Sin(phase * Mathf.PI);
            float n = (1f - Mathf.Cos(phase * Mathf.PI * 2f)) / 2f;
            float amt = danceBlend * level;
            hips += new Vector3(0f, s * danceTwist * TwistHipsRatio, s * danceRoll) * amt;
            spine += new Vector3(0f, -s * danceTwist, 0f) * amt;
            head += new Vector3(n * danceNod, 0f, -s * danceRoll * RollHeadRatio) * amt;
            bob += n * danceBob * amt;
        }
        pivot.localPosition = modelOffset + Vector3.up * bob;
        Vector3 look = LookEuler();
        Rotate(bHips, hips);
        Rotate(bSpine, spine);
        Rotate(bChest, postureCur.chest + look * chestFollow);
        Rotate(bHead, head + look);
    }

    // dönüş model uzayında uygulanır, kemiklerin yerel eksenleri rig'den rig'e değiştiği için dünya eksenleriyle çalışır
    private void Rotate(Transform bone, Vector3 euler)
    {
        if (bone == null || euler == Vector3.zero) return;
        bone.rotation = pivot.rotation * Quaternion.Euler(euler) * Quaternion.Inverse(pivot.rotation) * bone.rotation;
    }

    /// <summary>
    /// farenin dünya konumuna doğru baş dönüşü (pitch, yaw); sınırlı ve yumuşatılmış
    /// </summary>
    private Vector3 LookEuler()
    {
        Vector3 goal = Vector3.zero;
        if (lookFlag && cam != null && bHead != null)
        {
            float depth = Mathf.Abs(cam.transform.position.z - bHead.position.z);
            Vector3 mouse = cam.ScreenToWorldPoint(new Vector3(Input.mousePosition.x, Input.mousePosition.y, depth));
            Vector3 target = mouse + (cam.transform.position - bHead.position).normalized * lookDepth;
            Vector3 local = pivot.InverseTransformDirection(target - bHead.position);
            float yawDeg = Mathf.Clamp(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, -lookMaxYaw, lookMaxYaw);
            float pitchDeg = Mathf.Clamp(-Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg, -lookMaxPitch, lookMaxPitch);
            goal = new Vector3(pitchDeg, yawDeg, 0f) * lookWeight;
        }
        lookEuler = Vector3.Lerp(lookEuler, goal, 1f - Mathf.Exp(-lookSmooth * Time.deltaTime));
        return lookEuler;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireCube(transform.position + modelOffset + Vector3.up * targetHeight / 2f, new Vector3(targetHeight * .5f, targetHeight, targetHeight * .5f));
    }
}
