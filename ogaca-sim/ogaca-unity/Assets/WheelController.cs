using UnityEngine;
using System.Collections;

namespace VehicleControl
{
    public class WheelController : MonoBehaviour
    {
        public Transform[] wheelMeshes;
        public WheelCollider[] wheelColliders;
        public LineRenderer lineRenderer;

        [Header("Araç Genel Ayarları")]
        [SerializeField] private float motorTorku = 20f;
        [SerializeField] private float maksDireksiyonAcisi = 45f;
        [SerializeField] private float direksiyonYumusatma = 1.63f;
        [SerializeField] private float frenTorku = 1000f;

        [Header("Kaçınma Hareket Ayarları")]
        [SerializeField] private float yanalHareketMesafesi = 4.86f;
        [SerializeField] private float ileriHareketMesafesi = 15.49f;
        [SerializeField] private float yanalHareketSuresi = 1f;
        [SerializeField] private float ileriHareketSuresi = 1f;
        [SerializeField] private float geriHareketSuresi = 2f;

        [Header("SS Bölgesi Hareket Ayarları")]
        [SerializeField] private float ilerlemeHizi = 5f; // metre/saniye, aracın dönüştüğü sıradaki ileri hızı
        [SerializeField] private float donusSuresi = 4f; // dönüşü tamamlamak için geçen süre (saniye)
        [SerializeField] private float maxDireksiyonAcisi = 40f; // derece, maksimum direksiyon açısı
        [SerializeField] private float direksiyonYumusatmaHizi = 3f; // direksiyon açısını yumuşatmak için
        [SerializeField] private float yavaslamaSuresi = 1f; // dönüş öncesi yavaşlama süresi
        [SerializeField] private float frenGucu = 200f; // dönüş sonrası fren gücü

        [Header("Durak Manevra Ayarları")]
        [SerializeField] private float alignLaneDuration = 1f;
        [SerializeField] private float rightMoveDuration = 2f;
        [SerializeField] private float forwardMoveDuration = 2f;
        [SerializeField] private float leftMoveDuration = 2f;
        [SerializeField] private float rightSteerAngle = 30f;
        [SerializeField] private float leftSteerAngle = -30f;

        [Header("Durak2 Manevra Ayarları")]
        [SerializeField] private float alignLaneDurationDurak2 = 1.5f;
        [SerializeField] private float quickSlowDownDuration = 0.2f;
        [SerializeField] private float rightMoveDurationDurak2 = 3f;
        [SerializeField] private float forwardMoveDurationDurak2 = 3f;
        [SerializeField] private float leftMoveDurationDurak2 = 3f;

        private float currentSteerAngle = 0f;
        private float targetSteerAngle = 0f;
        private bool isMoving = true;
        private bool isAvoiding = false;
        private bool isHandlingSSBolgesiManeuver = false;
        private bool hasPerformedManeuverSSBolgesi = false;
        private bool isHandlingSBolgesiManeuver = false;
        private bool hasPerformedManeuverSBolgesi = false;
        private float lastCollisionTimeSSBolgesi = -5f;
        private float lastCollisionTimeSBolgesi = -5f;
        private bool isSignNearByCollider = false;
        private bool isSignNearByColliderDurak2 = false;
        private bool isPerformingDurakManeuver = false;
        private bool isPerformingDurak2Maneuver = false;
        private Rigidbody rb;
        private TcpImageSender imageSender;
        private PositionSender positionSender;
        private Color originalLineColor;

        public event System.Action<float> OnSteeringChanged;

        void Start()
        {
            rb = GetComponent<Rigidbody>();
            if (rb == null)
            {
                Debug.LogError("Rigidbody eksik!");
                return;
            }
            rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            rb.drag = 0.5f;
            rb.angularDrag = 1.0f;
            Debug.Log($"Rigidbody kütlesi: {rb.mass}, Drag: {rb.drag}, AngularDrag: {rb.angularDrag}, Constraints: {rb.constraints}");

            imageSender = FindObjectOfType<TcpImageSender>();
            if (imageSender == null)
            {
                Debug.LogError("TcpImageSender bulunamadı!");
            }

            positionSender = FindObjectOfType<PositionSender>();
            if (positionSender == null)
            {
                Debug.LogError("PositionSender bulunamadı!");
            }

            if (lineRenderer != null)
            {
                originalLineColor = lineRenderer.startColor;
            }
            else
            {
                Debug.LogError("LineRenderer eksik!");
            }

            foreach (var col in wheelColliders)
            {
                WheelFrictionCurve forwardFriction = col.forwardFriction;
                forwardFriction.stiffness = 1.5f;
                col.forwardFriction = forwardFriction;

                WheelFrictionCurve sidewaysFriction = col.sidewaysFriction;
                sidewaysFriction.stiffness = 2.0f;
                col.sidewaysFriction = sidewaysFriction;
            }

            Collider vehicleCollider = GetComponent<Collider>();
            if (vehicleCollider == null)
            {
                Debug.LogError("Araçta Collider eksik! Lütfen BoxCollider veya başka bir Collider ekleyin.");
            }
            else
            {
                Debug.Log($"Araç Collider'ı: {vehicleCollider.GetType().Name}, IsTrigger: {vehicleCollider.isTrigger}");
            }
        }

        void FixedUpdate()
        {
            if (isAvoiding || isHandlingSSBolgesiManeuver || isPerformingDurakManeuver || isPerformingDurak2Maneuver || isHandlingSBolgesiManeuver)
            {
                Debug.Log($"FixedUpdate durdu: isAvoiding={isAvoiding}, isHandlingSSBolgesiManeuver={isHandlingSSBolgesiManeuver}, isPerformingDurakManeuver={isPerformingDurakManeuver}, isPerformingDurak2Maneuver={isPerformingDurak2Maneuver}, isHandlingSBolgesiManeuver={isHandlingSBolgesiManeuver}, Hız={rb.velocity.magnitude}");
                return;
            }

            string command = imageSender?.LastReceivedCommand ?? "go";

            Debug.Log($"Komut: {command}, Durak yakın mı: {isSignNearByCollider}, Durak2 yakın mı: {isSignNearByColliderDurak2}, Araç Pozisyon: {transform.position}, Hız: {rb.velocity.magnitude}");

            if (isSignNearByCollider && command == "durak")
            {
                Debug.Log("Durak komutu alındı ve durak collider ile tespit edildi: Durak manevrası başlatılıyor.");
                StartCoroutine(DurakManevrasi());
            }
            else if (isSignNearByColliderDurak2 && command == "durak")
            {
                Debug.Log("Durak komutu alındı ve durak2 collider ile tespit edildi: Durak2 manevrası başlatılıyor.");
                StartCoroutine(Durak2Manevrasi());
            }
            else if (command == "yesil isik")
            {
                isMoving = true;
                DriveForward();
                SmoothSteer();
            }
            else if (command == "kirmizi isik")
            {
                Debug.Log("Kırmızı ışık: Yumuşak durma.");
                StartCoroutine(SmoothStop());
            }
            else
            {
                isMoving = true;
                DriveForward();
                SmoothSteer();
            }

            UpdateWheelVisuals();
        }

void OnTriggerEnter(Collider other)
{
    Debug.Log($"Trigger algılandı! Obje: {other.gameObject.name}, Tag: {other.gameObject.tag}, Pozisyon: {other.transform.position}");
    if (other.CompareTag("durak"))
    {
        isSignNearByCollider = true;
        Debug.Log($"Durak collider'ına girildi. Obje: {other.gameObject.name}, Pozisyon: {other.transform.position}");
    }
    else if (other.CompareTag("durak2"))
    {
        isSignNearByColliderDurak2 = true;
        Debug.Log($"Durak2 collider'ına girildi. Obje: {other.gameObject.name}, Pozisyon: {other.transform.position}");
    }
    else if (other.CompareTag("ss") && !isHandlingSSBolgesiManeuver && !hasPerformedManeuverSSBolgesi && Time.time - lastCollisionTimeSSBolgesi > 5f)
    {
        Debug.Log($"ss tag'lı trigger'a girildi, SS bölgesi manevrası başlatılıyor. Zaman: {Time.time}, Trigger pozisyonu: {other.transform.position}");
        lastCollisionTimeSSBolgesi = Time.time;
        StartCoroutine(SmoothStop(() => StartCoroutine(SSBolgesiManevrasi())));
    }
    else if (other.CompareTag("s") && !isHandlingSBolgesiManeuver && !hasPerformedManeuverSBolgesi && Time.time - lastCollisionTimeSBolgesi > 5f)
    {
        Debug.Log($"s tag'lı trigger'a girildi, S bölgesi manevrası başlatılıyor. Zaman: {Time.time}, Trigger pozisyonu: {other.transform.position}");
        lastCollisionTimeSBolgesi = Time.time;
        StartCoroutine(SmoothStop(() => StartCoroutine(SBolgesiManevrasi())));
    }
    else if (other.CompareTag("ss"))
    {
        Debug.LogWarning($"SS bölgesi manevrası başlatılmadı. Sebep: isHandlingSSBolgesiManeuver={isHandlingSSBolgesiManeuver}, hasPerformedManeuverSSBolgesi={hasPerformedManeuverSSBolgesi}, Zaman farkı={Time.time - lastCollisionTimeSSBolgesi}");
    }
    else if (other.CompareTag("s"))
    {
        Debug.LogWarning($"S bölgesi manevrası başlatılmadı. Sebep: isHandlingSBolgesiManeuver={isHandlingSBolgesiManeuver}, hasPerformedManeuverSBolgesi={hasPerformedManeuverSBolgesi}, Zaman farkı={Time.time - lastCollisionTimeSBolgesi}");
    }
}
        void OnTriggerExit(Collider other)
        {
            if (other.CompareTag("durak"))
            {
                isSignNearByCollider = false;
                Debug.Log("Durak collider'ından çıkıldı.");
            }
            else if (other.CompareTag("durak2"))
            {
                isSignNearByColliderDurak2 = false;
                Debug.Log("Durak2 collider'ından çıkıldı.");
            }
            else if (other.CompareTag("ss"))
            {
                Debug.Log("ss tag'lı trigger'dan çıkıldı, yeni SS bölgesi manevrası için hazır.");
                if (!isHandlingSSBolgesiManeuver)
                {
                    hasPerformedManeuverSSBolgesi = false;
                }
            }
            else if (other.CompareTag("s"))
            {
                Debug.Log("s tag'lı trigger'dan çıkıldı, yeni S bölgesi manevrası için hazır.");
                if (!isHandlingSBolgesiManeuver)
                {
                    hasPerformedManeuverSBolgesi = false;
                }
            }
        }

        public void SetSteering(float steeringInput)
        {
            if (isAvoiding || isHandlingSSBolgesiManeuver || isPerformingDurakManeuver || isPerformingDurak2Maneuver || isHandlingSBolgesiManeuver) return;
            float normalized = (steeringInput - 100f) / 100f;
            float maxDireksiyon = maksDireksiyonAcisi; // Use class-level maksDireksiyonAcisi
            targetSteerAngle = Mathf.Clamp(normalized * maxDireksiyon, -maxDireksiyon, maxDireksiyon);
            OnSteeringChanged?.Invoke(targetSteerAngle);
            Debug.Log($"Direksiyon açısı: {steeringInput} -> {targetSteerAngle}");
        }

        public void ApplyAvoidanceSteering(float avoidanceFactor)
        {
            targetSteerAngle = avoidanceFactor * maksDireksiyonAcisi;
            OnSteeringChanged?.Invoke(targetSteerAngle);
            Debug.Log($"Kaçınma direksiyonu: {avoidanceFactor} -> {targetSteerAngle}");
        }

        public void InstantStop()
        {
            isMoving = false;
            foreach (var col in wheelColliders)
            {
                col.motorTorque = 0f;
                col.brakeTorque = frenTorku;
            }
            if (rb != null)
            {
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            Debug.Log("Araba ani durduruldu.");
        }

        public void ResumeVehicle()
        {
            isMoving = true;
            isAvoiding = false;
            isHandlingSSBolgesiManeuver = false;
            isPerformingDurakManeuver = false;
            isPerformingDurak2Maneuver = false;
            isHandlingSBolgesiManeuver = false;
            targetSteerAngle = 0f;
            currentSteerAngle = 0f;
            foreach (var col in wheelColliders)
            {
                col.brakeTorque = 0f;
                col.motorTorque = 0f;
                col.steerAngle = 0f;
            }
            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            DriveForward();
            Debug.Log("Hareket devam ediyor, şerit takibine dönülüyor.");
        }

        public void StartAvoidanceManeuver()
        {
            if (!isAvoiding)
            {
                isAvoiding = true;
                Debug.Log("Kaçınma manevrası başlatıldı.");
                StartCoroutine(SmoothStop(() => StartCoroutine(CrabAvoidance())));
            }
            else
            {
                Debug.LogWarning("Kaçınma manevrası zaten aktif!");
            }
        }

        IEnumerator DurakManevrasi()
        {
            if (rb == null)
            {
                Debug.LogError("Rigidbody null, durak manevrası başlatılamadı!");
                yield break;
            }

            if (isPerformingDurakManeuver)
            {
                Debug.LogWarning("Durak manevrası zaten çalışıyor, yeni manevra başlatılmadı!");
                yield break;
            }

            isPerformingDurakManeuver = true;
            Debug.Log("Durak manevrası başlatıldı.");

            Debug.Log("Durak manevrası: Şerit ortalaması başlıyor...");
            float elapsedTime = 0f;
            while (elapsedTime < alignLaneDuration)
            {
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, 0f, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.75f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"Şerit ortalaması: Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("Şerit ortalaması tamamlandı.");

            yield return StartCoroutine(SmoothStop());
            Debug.Log("Durak manevrası: Yumuşak durma tamamlandı.");

            Debug.Log("Durak manevrası: Sağa hareket başlıyor...");
            elapsedTime = 0f;
            while (elapsedTime < rightMoveDuration)
            {
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, rightSteerAngle, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.75f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"Sağa hareket: Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("Sağa hareket tamamlandı.");

            Debug.Log("Durak manevrası: İleri hareket başlıyor...");
            elapsedTime = 0f;
            while (elapsedTime < forwardMoveDuration)
            {
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, 0f, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.75f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"İleri hareket: Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("İleri hareket tamamlandı.");

            Debug.Log("Durak manevrası: Sola hareket başlıyor...");
            elapsedTime = 0f;
            while (elapsedTime < leftMoveDuration)
            {
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, leftSteerAngle, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.75f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"Sola hareket: Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("Sola hareket tamamlandı.");

            isPerformingDurakManeuver = false;
            ResumeVehicle();
            Debug.Log("Durak manevrası tamamlandı, şerit takibine dönülüyor.");
        }

        IEnumerator Durak2Manevrasi()
        {
            if (rb == null)
            {
                Debug.LogError("Rigidbody null, durak2 manevrası başlatılamadı!");
                yield break;
            }

            if (isPerformingDurak2Maneuver)
            {
                Debug.LogWarning("Durak2 manevrası zaten çalışıyor, yeni manevra başlatılmadı!");
                yield break;
            }

            isPerformingDurak2Maneuver = true;
            Debug.Log("Durak2 manevrası başlatıldı.");

            Debug.Log("Durak2 manevrası: Şerit ortalaması başlıyor...");
            float elapsedTime = 0f;
            while (elapsedTime < alignLaneDurationDurak2)
            {
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, 0f, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.75f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"Şerit ortalaması (durak2): Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("Şerit ortalaması (durak2) tamamlandı.");

            yield return StartCoroutine(QuickSlowDown());
            Debug.Log("Durak2 manevrası: Hızlı yavaşlama tamamlandı.");

            Debug.Log("Durak2 manevrası: Sağa hareket başlıyor...");
            elapsedTime = 0f;
            while (elapsedTime < rightMoveDurationDurak2)
            {
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, rightSteerAngle, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.5f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"Sağa hareket (durak2): Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("Sağa hareket (durak2) tamamlandı.");

            Debug.Log("Durak2 manevrası: İleri hareket başlıyor...");
            elapsedTime = 0f;
            while (elapsedTime < forwardMoveDurationDurak2)
            {
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, 0f, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.5f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"İleri hareket (durak2): Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("İleri hareket (durak2) tamamlandı.");

            Debug.Log("Durak2 manevrası: Sola hareket başlıyor...");
            elapsedTime = 0f;
            while (elapsedTime < leftMoveDurationDurak2)
            {
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, leftSteerAngle, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.5f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"Sola hareket (durak2): Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("Sola hareket (durak2) tamamlandı.");

            isPerformingDurak2Maneuver = false;
            ResumeVehicle();
            Debug.Log("Durak2 manevrası tamamlandı, şerit takibine dönülüyor.");
        }

        IEnumerator QuickSlowDown()
        {
            Debug.Log("Hızlı yavaşlama başladı...");
            float elapsedTime = 0f;
            Vector3 initialVelocity = rb.velocity;
            float initialTorque = motorTorku;
            while (elapsedTime < quickSlowDownDuration)
            {
                float t = elapsedTime / quickSlowDownDuration;
                rb.velocity = Vector3.Lerp(initialVelocity, initialVelocity * 0.3f, t);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = Mathf.Lerp(initialTorque, motorTorku * 0.3f, t);
                    col.brakeTorque = Mathf.Lerp(0f, frenTorku * 0.5f, t);
                }
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log($"Hızlı yavaşlama tamamlandı. Hız: {rb.velocity.magnitude}");
        }

        IEnumerator SmoothStop(System.Action onComplete = null)
        {
            Debug.Log("Yumuşak durma başladı...");
            float elapsedTime = 0f;
            Vector3 initialVelocity = rb.velocity;
            while (elapsedTime < yavaslamaSuresi)
            {
                float t = elapsedTime / yavaslamaSuresi;
                rb.velocity = Vector3.Lerp(initialVelocity, Vector3.zero, t);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = Mathf.Lerp(motorTorku, 0f, t);
                    col.brakeTorque = Mathf.Lerp(0f, frenTorku, t);
                }
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            foreach (var col in wheelColliders)
            {
                col.motorTorque = 0f;
                col.brakeTorque = frenTorku;
            }
            isMoving = false;
            Debug.Log("Yumuşak durma tamamlandı.");
            onComplete?.Invoke();
        }

        IEnumerator SSBolgesiManevrasi()
        {
            if (rb == null) { Debug.LogError("Rigidbody yok!"); yield break; }
            if (isHandlingSSBolgesiManeuver) yield break;
            isHandlingSSBolgesiManeuver = true;
            Debug.Log("SS bölgesi manevrası başladı.");

            float elapsed = 0f;
            float donusSuresi = 14f;
            float maxDireksiyon = -31f;
            float ilerlemeHizi = 1.30f;
            float motorTorku = 50f;
            float frenGucu = 100f;

            // --- DÖNÜŞ ---
            while (elapsed < donusSuresi)
            {
                float t = elapsed / donusSuresi;
                float steer = Mathf.Lerp(0f, maxDireksiyon, t);

                if (wheelColliders.Length >= 2)
                {
                    wheelColliders[0].steerAngle = steer;
                    wheelColliders[1].steerAngle = steer;

                    foreach (var col in wheelColliders)
                    {
                        col.motorTorque = motorTorku;
                        col.brakeTorque = 0f;
                    }
                }

                rb.velocity = transform.forward * ilerlemeHizi;

                elapsed += Time.deltaTime;
                yield return null;
            }

            // --- 1 SANİYE DAHA DÜZ GİTSİN ---
            float ileriGitmeSuresi = 2f;
            elapsed = 0f;
            while (elapsed < ileriGitmeSuresi)
            {
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = 0f;
                    col.brakeTorque = 0f;
                    col.steerAngle = 0f;
                }

                rb.velocity = transform.forward * ilerlemeHizi;

                elapsed += Time.deltaTime;
                yield return null;
            }

            rb.velocity = Vector3.zero;

            Debug.Log("SS bölgesi manevrası bitti.");
            isHandlingSSBolgesiManeuver = false;
            ResumeVehicle();
        }

        IEnumerator SBolgesiManevrasi()
        {
            if (rb == null) { Debug.LogError("Rigidbody yok!"); yield break; }
            if (isHandlingSBolgesiManeuver) yield break;
            isHandlingSBolgesiManeuver = true;
            Debug.Log("S bölgesi manevrası başladı.");

            float elapsed = 0f;
            float donusSuresi = 14f;
            float maxDireksiyon = 32f;
            float ilerlemeHizi = 1.30f;
            float motorTorku = 50f;
            float frenGucu = 100f;

            // --- DÖNÜŞ ---
            while (elapsed < donusSuresi)
            {
                float t = elapsed / donusSuresi;
                float steer = Mathf.Lerp(0f, maxDireksiyon, t);

                if (wheelColliders.Length >= 2)
                {
                    wheelColliders[0].steerAngle = steer;
                    wheelColliders[1].steerAngle = steer;

                    foreach (var col in wheelColliders)
                    {
                        col.motorTorque = motorTorku;
                        col.brakeTorque = 0f;
                    }
                }

                rb.velocity = transform.forward * ilerlemeHizi;

                elapsed += Time.deltaTime;
                yield return null;
            }

            // --- 1 SANİYE DAHA DÜZ GİTSİN ---
            float ileriGitmeSuresi = 99f;
            elapsed = 0f;
            while (elapsed < ileriGitmeSuresi)
            {
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = 0f;
                    col.brakeTorque = 0f;
                    col.steerAngle = 0f;
                }

                rb.velocity = transform.forward * ilerlemeHizi;

                elapsed += Time.deltaTime;
                yield return null;
            }

            rb.velocity = Vector3.zero;

            Debug.Log("S bölgesi manevrası bitti.");
            isHandlingSBolgesiManeuver = false;
            ResumeVehicle();
        }

        IEnumerator CrabAvoidance()
        {
            if (rb == null)
            {
                Debug.LogError("Rigidbody null, kaçınma manevrası başlatılamadı!");
                isAvoiding = false;
                yield break;
            }

            if (lineRenderer != null)
            {
                lineRenderer.startColor = new Color32(240, 10, 10, 255);
                lineRenderer.endColor = new Color32(240, 10, 10, 255);
                Debug.Log("LineRenderer rengi #f00a0a olarak değiştirildi.");
                yield return new WaitForSeconds(1f);
                lineRenderer.startColor = originalLineColor;
                lineRenderer.endColor = originalLineColor;
                Debug.Log("LineRenderer rengi orijinale döndü.");
            }

            Debug.Log("Kaçınma: Geri hareket başlıyor... Süre: 3s");
            float elapsedTime = 0f;
            while (elapsedTime <0f)
            {
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = -motorTorku * 0.5f;
                    col.brakeTorque = 0f;
                    col.steerAngle = 0f;
                }
                Debug.Log($"Geri: Pozisyon = {transform.position}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("Geri hareket tamamlandı.");

            Debug.Log("Kaçınma: Sola hareket... Süre: 9s");
            elapsedTime = 0f;
            while (elapsedTime < 0f)
            {
                float t = elapsedTime / 0f;
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, -30f, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.75f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"Sola: Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("Sola hareket tamamlandı.");

            Debug.Log("Kaçınma: İleri hareket... Süre: 6s");
            elapsedTime = 0f;
            while (elapsedTime < 0f)
            {
                float t = elapsedTime / 0f;
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, 0f, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.75f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"İleri: Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("İleri hareket tamamlandı.");

            Debug.Log("Kaçınma: Sağa hareket... Süre: 7s");
            elapsedTime = 0f;
            while (elapsedTime < 0f)
            {
                float t = elapsedTime / 0f;
                currentSteerAngle = Mathf.Lerp(currentSteerAngle, 30f, direksiyonYumusatma * Time.deltaTime);
                foreach (var col in wheelColliders)
                {
                    col.motorTorque = motorTorku * 0.75f;
                    col.brakeTorque = 0f;
                    col.steerAngle = currentSteerAngle;
                }
                Debug.Log($"Sağa: Pozisyon = {transform.position}, Direksiyon = {currentSteerAngle}");
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            Debug.Log("Sağa hareket tamamlandı.");

            targetSteerAngle = 0f;
            currentSteerAngle = 0f;
            ResumeVehicle();
            Debug.Log("Kaçınma manevrası tamamlandı, şerit takibine dönülüyor.");
        }

        void SmoothSteer()
        {
            currentSteerAngle = Mathf.Lerp(currentSteerAngle, targetSteerAngle, direksiyonYumusatma * Time.deltaTime);
            if (wheelColliders.Length >= 2)
            {
                wheelColliders[0].steerAngle = currentSteerAngle;
                wheelColliders[1].steerAngle = currentSteerAngle;
            }
            Debug.Log($"SmoothSteer: currentSteerAngle = {currentSteerAngle}");
        }

        void DriveForward()
        {
            foreach (var col in wheelColliders)
            {
                col.motorTorque = motorTorku * 1.5f;
                col.brakeTorque = 0f;
            }
            Debug.Log($"DriveForward: motorTorku = {motorTorku}, Hız = {rb.velocity.magnitude}");
        }

        void UpdateWheelVisuals()
        {
            for (int i = 0; i < wheelColliders.Length; i++)
            {
                Vector3 pos;
                Quaternion rot;
                wheelColliders[i].GetWorldPose(out pos, out rot);
                wheelMeshes[i].position = pos;
                wheelMeshes[i].rotation = rot;
            }
        }
    }
}