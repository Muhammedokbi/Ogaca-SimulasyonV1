using UnityEngine;
using System.Net.Sockets;
using System.Text;
using System;
using System.Collections.Generic;
using System.Globalization; // DÜZELTME: Virgül yerine nokta için

public class PositionSender : MonoBehaviour
{
    [SerializeField] private string ip = "127.0.0.1";
    [SerializeField] private int port = 5000;
    [SerializeField] private float sendInterval = 0.1f;
    [SerializeField] private float boundaryThreshold = 0.1f;
    [SerializeField] private float moveSpeed = 20f;
    [SerializeField] private float rotationSpeed = 30f;
    [SerializeField] private float rotationSmoothing = 0.05f;
    [SerializeField] private float smoothMoveDampTime = 0.03f;
    [SerializeField] private GameObject pathPointPrefab;
    [SerializeField] private float pathPointScale = 0.5f;
    [SerializeField] private Color pathPointColor = Color.blue;

    private TcpClient client;
    private NetworkStream stream;
    private Vector3 lastPosition;
    private Vector3 velocity;
    private float timer;
    private bool isConnected;
    private int retryCount = 0;
    private const int maxRetries = 5;
    private const float reconnectDelay = 1f;
    private List<Vector3> pathPoints = new List<Vector3>();
    private List<bool> isBackwardPoint = new List<bool>();
    private List<GameObject> pathObjects = new List<GameObject>();
    private Queue<GameObject> pathObjectPool = new Queue<GameObject>();
    private int currentPathIndex = 0;
    private bool isFollowingPath = false;
    private bool waitingForNewPath = false;
    private GameObject targetMarker;
    private float lastSendTime;

    private const float UNITY_X_MIN = -500f;
    private const float UNITY_X_MAX = 500f;
    private const float UNITY_Z_MIN = -500f;
    private const float UNITY_Z_MAX = 500f;
    private const float WINDOW_WIDTH = 800f;
    private const float WINDOW_HEIGHT = 600f;

    void Start()
    {
        ConnectToServer();
        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null)
        {
            rb = gameObject.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ | RigidbodyConstraints.FreezePositionY;
            rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
            Debug.Log("[BİLGİ] Rigidbody otomatik eklendi.");
        }
        else
        {
            rb.useGravity = false;
            rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ | RigidbodyConstraints.FreezePositionY;
            rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        }

        targetMarker = new GameObject("TargetMarker");
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.transform.SetParent(targetMarker.transform);
        cube.transform.localScale = Vector3.one * 0.5f;
        cube.GetComponent<Renderer>().material.color = Color.red;
        cube.transform.position = transform.position;
    }

    void Update()
    {
        if (!isConnected) return;

        timer += Time.deltaTime;
        if (timer >= sendInterval)
        {
            timer = 0f;
            SendPosition();
            ReceivePathData();
        }

        if (isFollowingPath && pathPoints.Count > 0 && currentPathIndex < pathPoints.Count && !waitingForNewPath)
        {
            MoveToNextPoint();
        }
        else if (!isFollowingPath || waitingForNewPath)
        {
            if (Time.time - lastSendTime > 1f)
            {
                SendPathRequest();
                lastSendTime = Time.time;
            }
        }
    }

    void ConnectToServer()
    {
        if (retryCount >= maxRetries)
        {
            Debug.LogError($"[HATA] Maksimum bağlantı deneme sayısına ulaşıldı: {maxRetries}");
            return;
        }

        try
        {
            client = new TcpClient();
            client.NoDelay = true;
            client.Connect(ip, port);
            stream = client.GetStream();
            isConnected = true;
            retryCount = 0;
            Debug.Log($"[BAĞLANDI] {ip}:{port}");
        }
        catch (SocketException e)
        {
            isConnected = false;
            retryCount++;
            Debug.LogError($"[BAĞLANTI HATASI] {e.Message} (Deneme: {retryCount}/{maxRetries})");
            Invoke(nameof(RetryConnect), reconnectDelay);
        }
        catch (Exception e)
        {
            isConnected = false;
            retryCount++;
            Debug.LogError($"[GENEL BAĞLANTI HATASI] {e.Message} (Deneme: {retryCount}/{maxRetries})");
            Invoke(nameof(RetryConnect), reconnectDelay);
        }
    }

    void RetryConnect()
    {
        if (!isConnected)
        {
            Debug.Log("[TEKRAR DENENİYOR]");
            ConnectToServer();
        }
    }

    void SendPosition()
    {
        if (!isConnected || client == null || stream == null || !client.Connected || !stream.CanWrite)
        {
            Debug.LogWarning("[UYARI] Bağlantı yok veya soket kapalı, konum gönderilemedi!");
            isConnected = false;
            CloseConnection();
            Invoke(nameof(RetryConnect), reconnectDelay);
            return;
        }

        Vector3 pos = transform.position;
        Vector3 forward = transform.forward;

        if (Mathf.Abs(pos.x - UNITY_X_MAX) < boundaryThreshold || Mathf.Abs(pos.x - UNITY_X_MIN) < boundaryThreshold)
        {
            Debug.Log($"[BİLGİ] X sınırda: X={pos.x:F2}");
        }
        if (Mathf.Abs(pos.z - UNITY_Z_MAX) < boundaryThreshold || Mathf.Abs(pos.z - UNITY_Z_MIN) < boundaryThreshold)
        {
            Debug.Log($"[BİLGİ] Z sınırda: Z={pos.z:F2}");
        }

        if (Vector3.Distance(pos, lastPosition) > 0.001f)
        {
            // DÜZELTME: Ondalık sayılar için nokta kullan
            string message = string.Format(CultureInfo.InvariantCulture, 
                "POS:{0:F2},{1:F2},{2:F2},{3:F2},{4:F2}\n",
                pos.x, pos.y, pos.z, forward.x, forward.z);
            try
            {
                byte[] data = Encoding.ASCII.GetBytes(message);
                stream.Write(data, 0, data.Length);
                stream.Flush();
                lastPosition = pos;
                Debug.Log($"[GÖNDERİLDİ] {message.Trim()}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[GÖNDERME HATASI] {e.Message}");
                isConnected = false;
                CloseConnection();
                Invoke(nameof(RetryConnect), reconnectDelay);
            }
        }
    }

    void ReceivePathData()
    {
        if (!isConnected || client == null || stream == null || !client.Connected || !stream.CanRead)
        {
            Debug.LogWarning("[UYARI] Bağlantı yok veya okuma yapılamıyor, veri alınamadı!");
            return;
        }

        try
        {
            if (stream.DataAvailable)
            {
                byte[] buffer = new byte[1024];
                int bytesRead = stream.Read(buffer, 0, buffer.Length);
                string message = Encoding.ASCII.GetString(buffer, 0, bytesRead).Trim();
                Debug.Log($"[ALINDI] {message}");

                if (message.StartsWith("BACKWARD_PATH:"))
                {
                    pathPoints.Clear();
                    isBackwardPoint.Clear();
                    ClearPathObjects();
                    currentPathIndex = 0;
                    waitingForNewPath = false;

                    string[] parts = message.Split(';');
                    List<Vector2> backwardPoints = new List<Vector2>();
                    List<Vector2> pathPointsRaw = new List<Vector2>();

                    bool parsingBackward = true;
                    foreach (string part in parts)
                    {
                        if (part.StartsWith("BACKWARD_PATH:"))
                        {
                            string backwardData = part.Substring(14);
                            if (!string.IsNullOrEmpty(backwardData))
                            {
                                string[] points = backwardData.Split(';');
                                foreach (string point in points)
                                {
                                    if (string.IsNullOrEmpty(point)) continue;
                                    string[] coords = point.Split(',');
                                    if (coords.Length == 2 && float.TryParse(coords[0], NumberStyles.Any, CultureInfo.InvariantCulture, out float x) && float.TryParse(coords[1], NumberStyles.Any, CultureInfo.InvariantCulture, out float z))
                                    {
                                        backwardPoints.Add(new Vector2(x, z));
                                    }
                                }
                            }
                            parsingBackward = false;
                        }
                        else if (part.StartsWith("PATH:"))
                        {
                            string pathData = part.Substring(5);
                            if (!string.IsNullOrEmpty(pathData))
                            {
                                string[] points = pathData.Split(';');
                                foreach (string point in points)
                                {
                                    if (string.IsNullOrEmpty(point)) continue;
                                    string[] coords = point.Split(',');
                                    if (coords.Length == 2 && float.TryParse(coords[0], NumberStyles.Any, CultureInfo.InvariantCulture, out float x) && float.TryParse(coords[1], NumberStyles.Any, CultureInfo.InvariantCulture, out float z))
                                    {
                                        pathPointsRaw.Add(new Vector2(x, z));
                                    }
                                }
                            }
                        }
                        else if (!parsingBackward && !string.IsNullOrEmpty(part))
                        {
                            string[] coords = part.Split(',');
                            if (coords.Length == 2 && float.TryParse(coords[0], NumberStyles.Any, CultureInfo.InvariantCulture, out float x) && float.TryParse(coords[1], NumberStyles.Any, CultureInfo.InvariantCulture, out float z))
                            {
                                pathPointsRaw.Add(new Vector2(x, z));
                            }
                        }
                    }

                    foreach (Vector2 point in backwardPoints)
                    {
                        float unityX = (point.x / WINDOW_WIDTH) * (UNITY_X_MAX - UNITY_X_MIN) + UNITY_X_MIN;
                        float unityZ = ((WINDOW_HEIGHT - point.y) / WINDOW_HEIGHT) * (UNITY_Z_MAX - UNITY_Z_MIN) + UNITY_Z_MIN;
                        pathPoints.Add(new Vector3(unityX, transform.position.y, unityZ));
                        isBackwardPoint.Add(true);
                    }

                    foreach (Vector2 point in pathPointsRaw)
                    {
                        float unityX = (point.x / WINDOW_WIDTH) * (UNITY_X_MAX - UNITY_X_MIN) + UNITY_X_MIN;
                        float unityZ = ((WINDOW_HEIGHT - point.y) / WINDOW_HEIGHT) * (UNITY_Z_MAX - UNITY_Z_MIN) + UNITY_Z_MIN;
                        pathPoints.Add(new Vector3(unityX, transform.position.y, unityZ));
                        isBackwardPoint.Add(false);
                    }

                    if (pathPoints.Count > 0)
                    {
                        CreatePathObjects();
                        isFollowingPath = true;
                        Debug.Log($"[ROTA ALINDI] {pathPoints.Count} nokta (Geri: {backwardPoints.Count}, Normal: {pathPointsRaw.Count}), {pathObjects.Count} yol nesnesi oluşturuldu.");
                    }
                    else
                    {
                        Debug.LogWarning("[UYARI] Boş rota alındı, yeni talep gönderiliyor.");
                        isFollowingPath = false;
                        SendPathRequest();
                    }
                }
                else if (message.StartsWith("PATH:"))
                {
                    pathPoints.Clear();
                    isBackwardPoint.Clear();
                    ClearPathObjects();
                    currentPathIndex = 0;
                    waitingForNewPath = false;

                    string pathData = message.Substring(5);
                    string[] points = pathData.Split(';');
                    foreach (string point in points)
                    {
                        if (string.IsNullOrEmpty(point)) continue;
                        string[] coords = point.Split(',');
                        if (coords.Length == 2 && float.TryParse(coords[0], NumberStyles.Any, CultureInfo.InvariantCulture, out float x) && float.TryParse(coords[1], NumberStyles.Any, CultureInfo.InvariantCulture, out float z))
                        {
                            float unityX = (x / WINDOW_WIDTH) * (UNITY_X_MAX - UNITY_X_MIN) + UNITY_X_MIN;
                            float unityZ = ((WINDOW_HEIGHT - z) / WINDOW_HEIGHT) * (UNITY_Z_MAX - UNITY_Z_MIN) + UNITY_Z_MIN;
                            pathPoints.Add(new Vector3(unityX, transform.position.y, unityZ));
                            isBackwardPoint.Add(false);
                        }
                    }

                    if (pathPoints.Count > 0)
                    {
                        CreatePathObjects();
                        isFollowingPath = true;
                        Debug.Log($"[ROTA ALINDI] {pathPoints.Count} nokta, {pathObjects.Count} yol nesnesi oluşturuldu.");
                    }
                    else
                    {
                        Debug.LogWarning("[UYARI] Boş rota alındı, yeni talep gönderiliyor.");
                        isFollowingPath = false;
                        SendPathRequest();
                    }
                }
                else if (message == "STOP")
                {
                    isFollowingPath = false;
                    pathPoints.Clear();
                    isBackwardPoint.Clear();
                    ClearPathObjects();
                    Debug.Log("[BİLGİ] Durma sinyali alındı.");
                }
                else
                {
                    Debug.LogWarning($"[UYARI] Beklenmeyen mesaj: {message}");
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[ALMA HATASI] {e.Message}");
            isConnected = false;
            ClearPathObjects();
            CloseConnection();
            Invoke(nameof(RetryConnect), reconnectDelay);
        }
    }

    void CreatePathObjects()
    {
        if (pathPointPrefab == null)
        {
            Debug.LogWarning("[UYARI] PathPointPrefab atanmadı! Varsayılan küre kullanılıyor.");
            pathPointPrefab = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            pathPointPrefab.transform.localScale = Vector3.one * pathPointScale;
        }

        for (int i = 0; i < pathPoints.Count; i++)
        {
            Vector3 point = pathPoints[i];
            GameObject pathObj;
            if (pathObjectPool.Count > 0)
            {
                pathObj = pathObjectPool.Dequeue();
                pathObj.SetActive(true);
            }
            else
            {
                pathObj = Instantiate(pathPointPrefab, point, Quaternion.identity);
                pathObj.transform.localScale = Vector3.one * pathPointScale;
                Renderer renderer = pathObj.GetComponent<Renderer>();
                if (renderer != null)
                {
                    Material mat = new Material(Shader.Find("Standard"));
                    mat.color = isBackwardPoint[i] ? Color.red : pathPointColor;
                    renderer.material = mat;
                }
            }
            pathObj.transform.position = point;
            pathObj.name = $"PathPoint_{i}_{(isBackwardPoint[i] ? "Backward" : "Forward")}";
            pathObjects.Add(pathObj);
        }
        Debug.Log($"[BİLGİ] {pathObjects.Count} yol noktası nesnesi kullanıldı.");
    }

    void ClearPathObjects()
    {
        foreach (GameObject obj in pathObjects)
        {
            if (obj != null)
            {
                obj.SetActive(false);
                pathObjectPool.Enqueue(obj);
            }
        }
        pathObjects.Clear();
        Debug.Log("[BİLGİ] Yol noktası nesneleri havuza eklendi.");
    }

    void MoveToNextPoint()
    {
        if (pathPoints.Count == 0 || currentPathIndex >= pathPoints.Count)
        {
            isFollowingPath = false;
            ClearPathObjects();
            SendPathRequest();
            return;
        }

        Vector3 targetPoint = pathPoints[currentPathIndex];
        bool isBackward = isBackwardPoint[currentPathIndex];

        Vector3 directionToTarget = (targetPoint - transform.position).normalized;
        targetMarker.transform.position = targetPoint + directionToTarget * 2.0f;
        Vector3 direction = (targetMarker.transform.position - transform.position).normalized;

        Rigidbody rb = GetComponent<Rigidbody>();
        Vector3 targetPosition = Vector3.SmoothDamp(
            transform.position,
            targetPoint,
            ref velocity,
            smoothMoveDampTime,
            moveSpeed
        );

        if (Vector3.Distance(transform.position, targetPosition) > 0.01f)
        {
            rb.MovePosition(new Vector3(targetPosition.x, transform.position.y, targetPosition.z));
        }

        float distanceToTarget = Vector3.Distance(transform.position, targetPoint);
        if (distanceToTarget < 1f)
        {
            Debug.Log($"[BİLGİ] Nokta {currentPathIndex} ulaşıldı, {(isBackward ? "Geri hareket" : "Normal hareket")}");
            currentPathIndex++;
            if (currentPathIndex >= pathPoints.Count)
            {
                isFollowingPath = false;
                ClearPathObjects();
                Debug.Log("[ROTA TAMAMLANDI]");
                SendPathRequest();
            }
        }

        if (!isBackward)
        {
            if (direction.sqrMagnitude > 0.01f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(direction);
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    targetRotation,
                    rotationSmoothing * rotationSpeed * Time.deltaTime
                );
                transform.rotation = Quaternion.Euler(0, transform.rotation.eulerAngles.y, 0);
                Debug.Log($"[BİLGİ] Normal hareket: Rotasyon uygulanıyor, Hedef yön={direction}");
            }
        }
        else
        {
            Debug.Log($"[BİLGİ] Geri hareket: Rotasyon atlanıyor, Mevcut yön korunuyor={transform.forward}");
        }
    }

    void SendPathRequest()
    {
        if (!isConnected || client == null || stream == null || !client.Connected || !stream.CanWrite)
        {
            Debug.LogWarning("[UYARI] Bağlantı yok veya soket kapalı, rota talebi gönderilemedi!");
            isConnected = false;
            CloseConnection();
            Invoke(nameof(RetryConnect), reconnectDelay);
            return;
        }

        string message = "REQUEST_PATH\n";
        try
        {
            byte[] data = Encoding.ASCII.GetBytes(message);
            stream.Write(data, 0, data.Length);
            stream.Flush();
            Debug.Log("[GÖNDERİLDİ] Yeni rota talebi");
            waitingForNewPath = true;
        }
        catch (Exception e)
        {
            Debug.LogError($"[ROTA TALEP HATASI] {e.Message}");
            isConnected = false;
            CloseConnection();
            Invoke(nameof(RetryConnect), reconnectDelay);
        }
    }

    void OnTriggerEnter(Collider other)
    {
        Debug.Log($"[ÇARPIŞMA] Çarpılan obje: {other.gameObject.name}, Etiket: {other.gameObject.tag}, Collider Türü: {(other.isTrigger ? "Trigger" : "Collision")}");

        if (other == null || other.gameObject == null)
        {
            Debug.LogWarning("[UYARI] Çarpılan obje null, engel olarak işlenmedi!");
            return;
        }

        if (other.gameObject.CompareTag("AvoidFromDistance"))
        {
            pathPoints.Clear();
            isBackwardPoint.Clear();
            ClearPathObjects();
            currentPathIndex = 0;
            isFollowingPath = false;
            waitingForNewPath = true;

            SendObstacleSignal("AvoidFromDistance");
            Debug.Log($"[BİLGİ] AvoidFromDistance engeli algılandı, sinyal gönderildi.");
        }
        else
        {
            Debug.Log($"[BİLGİ] {other.gameObject.tag} tag'i yoksayıldı, sadece AvoidFromDistance işlenir.");
        }
    }

    void SendObstacleSignal(string obstacleType)
    {
        if (!isConnected || client == null || stream == null || !client.Connected || !stream.CanWrite)
        {
            Debug.LogWarning("[UYARI] Bağlantı yok veya soket kapalı, engel sinyali gönderilemedi!");
            isConnected = false;
            CloseConnection();
            Invoke(nameof(RetryConnect), reconnectDelay);
            return;
        }

        string message = $"OBSTACLE:{obstacleType}\n";
        try
        {
            byte[] data = Encoding.ASCII.GetBytes(message);
            stream.Write(data, 0, data.Length);
            stream.Flush();
            Debug.Log($"[GÖNDERİLDİ] Engel sinyali: {obstacleType}");
            SendPathRequest();
        }
        catch (Exception e)
        {
            Debug.LogError($"[ENGEL SİNYALİ HATASI] {e.Message}");
            isConnected = false;
            CloseConnection();
            Invoke(nameof(RetryConnect), reconnectDelay);
        }
    }

    void CloseConnection()
    {
        try
        {
            stream?.Close();
            client?.Close();
        }
        catch (Exception e)
        {
            Debug.LogError($"[KAPATMA HATASI] {e.Message}");
        }
        finally
        {
            stream = null;
            client = null;
            isConnected = false;
        }
    }

    void OnApplicationQuit()
    {
        ClearPathObjects();
        if (targetMarker != null) Destroy(targetMarker);
        CloseConnection();
        Debug.Log("[KAPATILDI] Bağlantı sonlandı.");
    }

    void OnDestroy()
    {
        OnApplicationQuit();
    }
}