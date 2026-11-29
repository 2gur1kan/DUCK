using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// duck'ın ana kontrolcüsü: rastgele yürür, uçar, konuşur; fareyle tutulup sürüklenir ve fırlatılır
/// - sohbet açıkken Busy ile yatayda durur, zaman (timeScale) durdurulmaz
/// - manuel mod shift+M ile açılır (shift+I sohbete ayrıldı)
/// - sürüklerken UniWindowController'ın otomatik tıklama geçirme testi askıya alınır
/// </summary>
public class CController : MonoBehaviour
{
    public enum CharacterState { Idle, Walk, Fly, Talk }

    [Header("Movement")]
    public float moveSpeed = 3f;
    public float flySpeed = 4f;
    [SerializeField] private float accel = 40f; // yatay hız değişim ivmesi
    [SerializeField] private float edgeMargin = .8f; // ekran kenarına bu kadar yaklaşınca yön değiştirir

    [Header("Audio (Talk System)")]
    [SerializeField] private AudioSource audioSource; // ses çalacak bileşen
    [SerializeField] private AudioClip[] talkSounds; // rastgele çalınacak konuşma sesleri

    [Header("Animator")]
    [SerializeField] private Animator animator;

    [Header("Ground Check")]
    [SerializeField] private Transform groundCheckPoint;
    [SerializeField] private float rayDistance = 0.4f;
    [SerializeField] private LayerMask excludeLayers;
    [SerializeField] private bool isGrounded;
    [SerializeField] private float groundCheckInterval = 0.1f;

    [Header("Drag")]
    [SerializeField] private float grabRadius = .3f; // duck çevresine tutma toleransı (dünya birimi)
    [SerializeField] private float dragMargin = .3f; // sürüklerken ekran kenarından uzak durma payı
    [SerializeField, Range(0f, 1f)] private float dragVelBlend = .5f; // fırlatma hızı yumuşatma
    [SerializeField] private float throwScale = 1f;
    [SerializeField] private float maxThrowSpeed = 15f;
    [SerializeField] private float throwTime = .6f; // bırakınca fiziğin serbest kaldığı süre

    [Header("Input")]
    [SerializeField] private KeyCode modifierKey = KeyCode.LeftShift;
    [SerializeField] private KeyCode manualKey = KeyCode.M; // eskiden I idi, sohbetle çakışıyordu

    [Header("Talk Lines")]
    [SerializeField] private string[] talkLines = { "Vak!", "Karnım acıktı vak...", "Biraz yürüsem mi?", "Bugün hava çok güzel vak!", "Bana bir şey sor!" }; // kendiliğinden konuşurken balonda çıkar

    [Header("Karar : Olasılıklar")]
    [SerializeField, Range(0f, 1f)] private float talkChance = .15f; // yerdeyken konuşma
    [SerializeField, Range(0f, 1f)] private float flyChance = .15f; // yerdeyken havalanma
    [SerializeField, Range(0f, 1f)] private float airMoveChance = .9f; // havadayken hareket sürsün
    [SerializeField, Range(0f, 1f)] private float restChance = .5f; // adım sonrası durup bekleme

    [Header("Karar : Süreler")]
    [SerializeField] private float walkTimeMin = 1.5f;
    [SerializeField] private float walkTimeMax = 3f;
    [SerializeField] private float takeoffTime = .8f;
    [SerializeField] private float airTimeMin = 1f;
    [SerializeField] private float airTimeMax = 2.5f;
    [SerializeField] private float restTimeMin = 1f;
    [SerializeField] private float restTimeMax = 2f;
    [SerializeField] private float talkFallbackSec = 1.5f; // ses yoksa konuşma kilidi süresi

    [Header("Karar : Diğer")]
    [SerializeField] private float airDirYMin = -.3f;
    [SerializeField] private float airDirYMax = .8f;
    [SerializeField] private float walkVelLimit = .1f; // bundan yavaşsa idle
    [SerializeField] private float flipLimit = .1f; // bundan küçük x hareketinde yön değişmez

    private Rigidbody2D rb;
    private DuckAvatar avatar; // 3D humanoid görünüm, yoksa sprite
    private Camera cam;
    private Vector2 movement;
    private Coroutine autoRoutine;
    private Coroutine groundCheckRoutine;
    private bool manualControl;
    private bool facingRight = true;
    private bool isTalking = false; // konuşma durumunu kilitlemek için
    private bool busyFlag = false; // sohbet vb. arayüz açıkken true
    private bool danceFlag = false; // müzik çalarken ya da elle dans açıkken true
    private bool sleepFlag = false; // kullanıcı uzun süre boşta kalınca (DuckMood) true

    // sürükleme durumu
    private bool dragFlag = false;
    private bool savedHitTestFlag = true;
    private Vector2 dragOffset;
    private Vector2 lastMouse;
    private Vector2 dragVel;
    private float savedGravity;
    private float throwTimer;

    private WaitForSeconds groundCheckWait;
    private WaitForFixedUpdate waitForFixedUpdate;

    // animator hash
    private int walkHash;
    private int flyHash;
    private int idleHash;
    private int talkHash;
    private int lastTriggerHash;

    // başka sınıfın değer vermesi için set-only property
    public bool Busy { set => busyFlag = value; }

    // menü ve etkileşimler duck'ın tutulup tutulmadığını okuyabilsin
    public bool Dragging { get => dragFlag; }

    public DuckAvatar Avatar { get => avatar; }

    // dans halindeyken yürümez, yerinde dans eder (DuckMusic bunu sürer)
    public bool Dancing { get => danceFlag; set => danceFlag = value; }

    // uyurken yürümez, Sleep animasyonunda durur
    public bool Sleeping { get => sleepFlag; set => sleepFlag = value; }

    // fizik durumundan animasyon durumu
    private DuckAnim CurrentAnim
    {
        get
        {
            if (isTalking) return DuckAnim.Talk;
            if (dragFlag) return DuckAnim.Held;
            if (throwTimer > 0f) return DuckAnim.Throw;
            if (!isGrounded) return DuckAnim.Fly;
            if (sleepFlag) return DuckAnim.Sleep;
            if (danceFlag) return DuckAnim.Dance;
            return Mathf.Abs(Vel.x) > walkVelLimit ? DuckAnim.Walk : DuckAnim.Idle;
        }
    }

    // fare şu an duck'ın üstünde mi (sağ tık menüsü için)
    public bool IsMouseOver { get => cam != null && IsOverDuck(MouseWorld); }

    public bool Muted
    {
        get => audioSource != null && audioSource.mute;
        set
        {
            if (audioSource != null) audioSource.mute = value;
            if (DuckVoice.Instance != null) DuckVoice.Instance.Muted = value; // konuşma sesi de susar
            if (DuckMusic.Instance != null) DuckMusic.Instance.Muted = value; // müzik de
        }
    }

    private bool CanTalk { get => (talkSounds != null && talkSounds.Length > 0) || talkLines.Length > 0; }

    private string RandomLine { get => talkLines.Length == 0 ? "" : talkLines[Random.Range(0, talkLines.Length)]; }

    // unity 6 ile eski sürüm arasındaki velocity adı farkı
    private Vector2 Vel
    {
#if UNITY_6000_0_OR_NEWER
        get => rb.linearVelocity;
        set => rb.linearVelocity = value;
#else
        get => rb.velocity;
        set => rb.velocity = value;
#endif
    }

    private float RandomSign => Random.value > .5f ? 1f : -1f;

    private Vector2 MouseWorld => cam.ScreenToWorldPoint(Input.mousePosition);

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (rb == null) rb = GetComponent<Rigidbody2D>();
        if (cam == null) cam = Camera.main;
        avatar = GetComponent<DuckAvatar>();
        if (animator == null) animator = GetComponentInChildren<Animator>(); // animator çocuk nesnede
        if (groundCheckPoint == null) groundCheckPoint = transform;
        if (audioSource == null) audioSource = GetComponent<AudioSource>();

        groundCheckWait = new WaitForSeconds(groundCheckInterval);
        waitForFixedUpdate = new WaitForFixedUpdate();

        walkHash = Animator.StringToHash("walk");
        flyHash = Animator.StringToHash("fly");
        idleHash = Animator.StringToHash("idle");
        talkHash = Animator.StringToHash("talk");

        groundCheckRoutine = StartCoroutine(GroundCheckRoutine());
    }

    protected void Start() => StartAuto();

    protected void Update()
    {
        HandleInput();
        HandleDrag();
        UpdateAnimation();
    }

    protected void FixedUpdate() => Move();

    private void OnDestroy()
    {
        if (groundCheckRoutine != null) StopCoroutine(groundCheckRoutine);
        if (autoRoutine != null) StopCoroutine(autoRoutine);
        if (dragFlag) SuspendHitTest(false);
    }

    ////////////////////// giriş

    /// <summary>
    /// shift+M ile manuel modu açar kapatır, manuelde otomatik rutin ve ses durur
    /// </summary>
    protected void HandleInput()
    {
        if (!Input.GetKeyDown(manualKey) || !Input.GetKey(modifierKey)) return;
        manualControl = !manualControl;
        if (!manualControl)
        {
            StartAuto();
            return;
        }
        if (autoRoutine != null) StopCoroutine(autoRoutine);
        StopTalk();
        movement = Vector2.zero;
        if (rb != null) Vel = Vector2.zero;
    }

    /// <summary>
    /// dışarıdan (menü, hafıza, etkileşim) duck'a konuşturur: balon açılır, yerdeyse ve boştaysa hareket kilitlenir
    /// </summary>
    public void Say(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (isTalking || dragFlag || !isGrounded)
        {
            if (SpeechBubble.Instance != null) SpeechBubble.Instance.Show(text); // havadayken sadece balon
            return;
        }
        StartCoroutine(TalkRoutine(text));
    }

    /// <summary>
    /// tek seferlik etkileşim animasyonu (Pet, Eat, Wave...) oynatır, 3D modelde klip varsa true döner
    /// </summary>
    public bool Play(DuckAnim anim) => avatar != null && avatar.PlayOneShot(anim);

    /// <summary>
    /// duck'ı kameranın ortasına getirir (ekran dışında kaybolursa)
    /// </summary>
    public void Recenter()
    {
        if (cam == null || rb == null) return;
        rb.position = cam.transform.position;
        Vel = Vector2.zero;
        throwTimer = 0f;
    }

    private void StopTalk()
    {
        if (audioSource != null && audioSource.isPlaying) audioSource.Stop();
        isTalking = false;
    }

    ////////////////////// sürükleme ve fırlatma

    /// <summary>
    /// sol tuş duck üzerindeyse tutar, basılıyken fareyi izler, bırakınca fırlatır
    /// arayüze tıklanıyorsa tutmaz
    /// </summary>
    private void HandleDrag()
    {
        if (cam == null || rb == null) return;
        if (dragFlag)
        {
            UpdateDrag();
            return;
        }
        if (!Input.GetMouseButtonDown(0)) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        Vector2 gg = MouseWorld;
        if (IsOverDuck(gg)) StartDrag(gg);
    }

    // duvarların collider'ları sayılmaz, sadece bu duck'a ait olanlar
    private bool IsOverDuck(Vector2 point)
    {
        foreach (Collider2D gg in Physics2D.OverlapCircleAll(point, grabRadius))
            if (gg.GetComponentInParent<CController>() == this) return true;
        return false;
    }

    private void StartDrag(Vector2 mouse)
    {
        dragFlag = true;
        dragOffset = (Vector2)transform.position - mouse;
        lastMouse = mouse;
        dragVel = Vector2.zero;
        throwTimer = 0f;
        movement = Vector2.zero;
        StopTalk();
        savedGravity = rb.gravityScale;
        rb.gravityScale = 0f; // tutulurken düşmesin
        Vel = Vector2.zero;
        SuspendHitTest(true);
    }

    private void UpdateDrag()
    {
        if (!Input.GetMouseButton(0))
        {
            EndDrag();
            return;
        }
        Vector2 mouse = MouseWorld;
        Rect view = GetView();
        Vector2 gg = mouse + dragOffset;
        gg.x = Mathf.Clamp(gg.x, view.xMin + dragMargin, view.xMax - dragMargin);
        gg.y = Mathf.Clamp(gg.y, view.yMin + dragMargin, view.yMax - dragMargin);
        rb.position = gg;
        dragVel = Vector2.Lerp(dragVel, (mouse - lastMouse) / Mathf.Max(Time.deltaTime, Mathf.Epsilon), dragVelBlend);
        lastMouse = mouse;
    }

    // bırakınca fare hızıyla fırlatır, throwTime boyunca hareket kodu hıza karışmaz
    private void EndDrag()
    {
        dragFlag = false;
        rb.gravityScale = savedGravity;
        Vel = Vector2.ClampMagnitude(dragVel * throwScale, maxThrowSpeed);
        throwTimer = throwTime;
        SuspendHitTest(false);
    }

    /// <summary>
    /// sürüklerken pencere tıklama geçirme testini kapatır (duck fareden geride kalırsa sürükleme kopmasın)
    /// </summary>
    private void SuspendHitTest(bool suspend)
    {
        Kirurobo.UniWindowController gg = Kirurobo.UniWindowController.current;
        if (gg == null) return;
        if (suspend)
        {
            savedHitTestFlag = gg.isHitTestEnabled;
            gg.isHitTestEnabled = false;
            gg.isClickThrough = false;
        }
        else gg.isHitTestEnabled = savedHitTestFlag;
    }

    // kameranın dünya koordinatındaki görüş alanı (ortografik)
    private Rect GetView()
    {
        float gg = cam.orthographicSize;
        Vector2 c = cam.transform.position;
        return new Rect(c.x - gg * cam.aspect, c.y - gg, gg * 2f * cam.aspect, gg * 2f);
    }

    ////////////////////// hareket

    /// <summary>
    /// tutulurken hiç, fırlatma sonrası kısa süre hareket kodu karışmaz
    /// konuşurken tamamen, sohbet açıkken yatayda durur (düşme sürer)
    /// </summary>
    protected void Move()
    {
        if (rb == null || dragFlag) return;
        if (throwTimer > 0f)
        {
            throwTimer -= Time.fixedDeltaTime;
            return;
        }
        if (isTalking)
        {
            Vel = Vector2.zero;
            return;
        }
        if (busyFlag || danceFlag || sleepFlag)
        {
            Vel = new Vector2(0f, Vel.y);
            return;
        }
        TurnAtEdge();
        Vector2 gg = !isGrounded && movement == Vector2.zero ? new Vector2(0f, Vel.y) : movement;
        Vel = new Vector2(Mathf.MoveTowards(Vel.x, gg.x, accel * Time.fixedDeltaTime), gg.y);
        HandleFlip();
    }

    // ekran kenarına doğru giderken kenara yaklaşınca yönü çevirir, duvara yaslanıp kalmasın
    private void TurnAtEdge()
    {
        if (cam == null || movement.x == 0f) return;
        Rect view = GetView();
        float gg = transform.position.x;
        if ((movement.x > 0f && gg > view.xMax - edgeMargin) || (movement.x < 0f && gg < view.xMin + edgeMargin)) movement.x = -movement.x;
    }

    protected void HandleFlip()
    {
        if (isTalking) return;
        if (movement.x > flipLimit && !facingRight) Flip(true);
        else if (movement.x < -flipLimit && facingRight) Flip(false);
    }

    protected void Flip(bool faceRight)
    {
        facingRight = faceRight;
        if (avatar != null && avatar.Active)
        {
            avatar.Face(faceRight); // 3D modelde yön y dönüşüyle verilir, kök ölçek aynalanmaz
            return;
        }
        Vector3 gg = transform.localScale;
        gg.x = faceRight ? -Mathf.Abs(gg.x) : Mathf.Abs(gg.x);
        transform.localScale = gg;
    }

    ////////////////////// animasyon

    protected void UpdateAnimation()
    {
        if (rb == null) return;
        if (avatar != null && avatar.Active) avatar.SetState(CurrentAnim, Mathf.Abs(Vel.x));
        if (isTalking)
        {
            PlayAnimation(talkHash); // konuşurken diğer kurallar ezmesin
            return;
        }
        if (dragFlag || !isGrounded) PlayAnimation(flyHash); // tutulurken de havadaki duruş
        else PlayAnimation(Mathf.Abs(Vel.x) > walkVelLimit ? walkHash : idleHash);
    }

    private void PlayAnimation(int triggerHash)
    {
        if (animator == null || lastTriggerHash == triggerHash) return;
        animator.ResetTrigger(walkHash);
        animator.ResetTrigger(flyHash);
        animator.ResetTrigger(idleHash);
        animator.ResetTrigger(talkHash);
        animator.SetTrigger(triggerHash);
        lastTriggerHash = triggerHash;
    }

    ////////////////////// zemin kontrolü

    private IEnumerator GroundCheckRoutine()
    {
        int gg = ~excludeLayers;
        while (true)
        {
            RaycastHit2D hit = Physics2D.Raycast(groundCheckPoint.position, Vector2.down, rayDistance, gg);
            isGrounded = hit.collider != null && hit.collider.CompareTag("wall");
            yield return groundCheckWait;
        }
    }

    ////////////////////// otomatik davranış

    protected void StartAuto()
    {
        if (autoRoutine != null) StopCoroutine(autoRoutine);
        autoRoutine = StartCoroutine(AutoMove());
    }

    protected IEnumerator AutoMove()
    {
        while (!manualControl)
        {
            while (busyFlag || dragFlag || danceFlag || sleepFlag || throwTimer > 0f) yield return null; // sohbet, dans, uyku, tutma ve fırlatma sırasında karar verme
            if (isGrounded) yield return StartCoroutine(GroundStep());
            else yield return StartCoroutine(AirStep());

            if (!isGrounded || isTalking || Random.value >= restChance) continue;
            movement = Vector2.zero;
            yield return new WaitForSeconds(Random.Range(restTimeMin, restTimeMax));
        }
    }

    /// <summary>
    /// yerdeyken konuş, yürü ya da havalan; konuşma sesi yoksa yürümeye düşer
    /// </summary>
    private IEnumerator GroundStep()
    {
        float gg = Random.value;
        if (gg < talkChance && CanTalk) yield return StartCoroutine(TalkRoutine(RandomLine));
        else if (gg < 1f - flyChance)
        {
            movement = new Vector2(RandomSign * moveSpeed, 0f);
            yield return new WaitForSeconds(Random.Range(walkTimeMin, walkTimeMax));
        }
        else
        {
            movement = new Vector2(Random.Range(-1f, 1f) * moveSpeed, flySpeed);
            yield return new WaitForSeconds(takeoffTime);
        }
    }

    /// <summary>
    /// havadayken uçmaya devam et ya da durup yere inmeyi bekle, havada asla konuşmaz
    /// </summary>
    private IEnumerator AirStep()
    {
        if (Random.value < airMoveChance)
        {
            movement = new Vector2(RandomSign * moveSpeed, Random.Range(airDirYMin, airDirYMax) * flySpeed);
            yield return new WaitForSeconds(Random.Range(airTimeMin, airTimeMax));
        }
        else
        {
            movement = Vector2.zero;
            while (!isGrounded && !dragFlag) yield return waitForFixedUpdate;
        }
    }

    /// <summary>
    /// rastgele konuşma sesi çalar, varsa balonda cümleyi gösterir; ses ya da balon süresi kadar hareketi ve animasyonu kilitler
    /// tutulunca ses kesilir, süre dolunca kilit tekrar açılır (iki kez kapatmak sorun değil)
    /// </summary>
    private IEnumerator TalkRoutine(string line)
    {
        isTalking = true;
        movement = Vector2.zero;
        if (rb != null) Vel = Vector2.zero;

        float wait = talkFallbackSec; // ses okunamazsa kilitte kalmasın
        bool voiceActive = DuckVoice.Instance != null && DuckVoice.Instance.Active; // konuşma sesi varsa vak klibi çalınmaz
        if (!voiceActive && talkSounds != null && talkSounds.Length > 0 && audioSource != null)
        {
            AudioClip gg = talkSounds[Random.Range(0, talkSounds.Length)];
            if (gg != null)
            {
                audioSource.clip = gg;
                audioSource.Play();
                wait = gg.length;
            }
        }
        if (!string.IsNullOrEmpty(line) && SpeechBubble.Instance != null)
        {
            SpeechBubble.Instance.Show(line);
            wait = Mathf.Max(wait, SpeechBubble.Instance.Duration(line));
        }
        yield return new WaitForSeconds(wait);

        isTalking = false;
    }

    private void OnDrawGizmos()
    {
        if (groundCheckPoint == null) return;
        Gizmos.color = isGrounded ? Color.green : Color.red;
        Gizmos.DrawLine(groundCheckPoint.position, groundCheckPoint.position + Vector3.down * rayDistance);
    }
}
