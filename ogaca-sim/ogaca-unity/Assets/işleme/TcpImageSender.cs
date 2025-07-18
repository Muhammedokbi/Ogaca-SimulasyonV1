using UnityEngine;
using System;
using System.Net.Sockets;
using System.Collections;
using VehicleControl; // Yeni: WheelController için ad alanı
public class TcpImageSender : MonoBehaviour
{
    [SerializeField] private string serverIp = "127.0.0.1";
    [SerializeField] private int serverPort = 12345;
    [SerializeField] private Camera captureCamera;
    [SerializeField, Range(0.1f, 5f)] private float captureInterval = 0.2f;
    [SerializeField, Range(1f, 50f)] private float detectionThreshold = 5f; // Yeni: Tabela algılama mesafesi
    public string LastReceivedCommand { get; private set; } = "go";
    public bool IsSignNear { get; private set; } = false;
    public Vector2? SignPosition { get; private set; } = null;
    public Camera CaptureCamera => captureCamera; // WheelController için getter
    private TcpClient client;
    private NetworkStream stream;
    private bool isRunning = false;
    private WebSocketClient wsClient;
    private int retryCount = 0;
    private const int maxRetries = 5;
    private const float retryDelay = 3f;
    private Transform vehicleTransform; // Araç pozisyonu için

    void Start()
    {
        if (captureCamera == null)
        {
            Debug.LogError("CaptureCamera atanmamış!");
            return;
        }

        // WheelController'ın bağlı olduğu GameObject'in transform'unu al
        vehicleTransform = FindObjectOfType<WheelController>()?.transform;
        if (vehicleTransform == null)
        {
            Debug.LogError("WheelController bulunamadı, araç pozisyonu alınamıyor!");
        }

        wsClient = gameObject.AddComponent<WebSocketClient>();
        wsClient.ModuleName = "ImageProcessing";
        wsClient.OnMessageReceived += HandleMessage;
        StartCoroutine(ConnectAndCommunicate());
    }

    IEnumerator ConnectAndCommunicate()
    {
        while (retryCount < maxRetries)
        {
            if (TryConnect())
            {
                retryCount = 0;
                yield return StartCoroutine(CommunicationRoutine());
            }
            else
            {
                retryCount++;
                Debug.LogWarning($"Bağlantı denemesi başarısız (Deneme: {retryCount}/{maxRetries}). {retryDelay} saniye sonra tekrar denenecek...");
                yield return new WaitForSeconds(retryDelay);
            }
        }

        if (!isRunning)
        {
            Debug.LogError($"Maksimum bağlantı deneme sayısına ulaşıldı: {retryCount}/{maxRetries}");
        }
    }

    bool TryConnect()
    {
        try
        {
            client = new TcpClient();
            client.Connect(serverIp, serverPort);
            stream = client.GetStream();
            isRunning = true;
            Debug.Log($"Sunucuya bağlandı: {serverIp}:{serverPort}");
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError($"Bağlantı hatası: {e.Message}");
            return false;
        }
    }

    IEnumerator CommunicationRoutine()
    {
        while (isRunning)
        {
            byte[] imageBytes = CaptureCameraFrame();
            try
            {
                byte[] lengthBytes = BitConverter.GetBytes(imageBytes.Length);
                stream.Write(lengthBytes, 0, lengthBytes.Length);
                stream.Write(imageBytes, 0, imageBytes.Length);
            }
            catch (Exception e)
            {
                Debug.LogError($"Veri gönderme hatası: {e.Message}");
                isRunning = false;
                break;
            }

            byte[] buffer = new byte[1024];
            int bytesRead;
            try
            {
                bytesRead = stream.Read(buffer, 0, buffer.Length);
                if (bytesRead > 0)
                {
                    string response = System.Text.Encoding.ASCII.GetString(buffer, 0, bytesRead).Trim();
                    try
                    {
                        var jsonData = JsonUtility.FromJson<MessageData>(response);
                        LastReceivedCommand = jsonData.data.object_name;
                        bool serverIsSignNear = jsonData.data.is_sign_near;
                        SignPosition = jsonData.data.position != null ? new Vector2(jsonData.data.position.x, jsonData.data.position.y) : null;

                        // Yerel mesafe kontrolü
                        if (serverIsSignNear && SignPosition.HasValue && vehicleTransform != null)
                        {
                            float distance = Vector2.Distance(SignPosition.Value, new Vector2(vehicleTransform.position.x, vehicleTransform.position.z));
                            IsSignNear = distance < detectionThreshold;
                            Debug.Log($"Sunucudan gelen is_sign_near: {serverIsSignNear}, Mesafe: {distance}, Eşik: {detectionThreshold}, IsSignNear: {IsSignNear}");
                        }
                        else
                        {
                            IsSignNear = false;
                        }

                        Debug.Log($"Sunucudan komut alındı: {response}, Tabela yakın mı: {IsSignNear}, Pozisyon: {SignPosition}");
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"JSON parse hatası: {e.Message}");
                        LastReceivedCommand = "kirmizi isik";
                        IsSignNear = false;
                        SignPosition = null;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"Cevap alma hatası: {e.Message}");
                LastReceivedCommand = "kirmizi isik";
                IsSignNear = false;
                SignPosition = null;
                isRunning = false;
                break;
            }

            yield return new WaitForSeconds(captureInterval);
        }

        Cleanup();
        if (retryCount < maxRetries)
        {
            yield return new WaitForSeconds(retryDelay);
            StartCoroutine(ConnectAndCommunicate());
        }
    }

    void HandleMessage(string message)
    {
        try
        {
            var jsonData = JsonUtility.FromJson<MessageData>(message);
            LastReceivedCommand = jsonData.data.object_name;
            bool serverIsSignNear = jsonData.data.is_sign_near;
            SignPosition = jsonData.data.position != null ? new Vector2(jsonData.data.position.x, jsonData.data.position.y) : null;

            // Yerel mesafe kontrolü
            if (serverIsSignNear && SignPosition.HasValue && vehicleTransform != null)
            {
                float distance = Vector2.Distance(SignPosition.Value, new Vector2(vehicleTransform.position.x, vehicleTransform.position.z));
                IsSignNear = distance < detectionThreshold;
                Debug.Log($"WebSocket is_sign_near: {serverIsSignNear}, Mesafe: {distance}, Eşik: {detectionThreshold}, IsSignNear: {IsSignNear}");
            }
            else
            {
                IsSignNear = false;
            }

            Debug.Log($"WebSocket mesajı: {message}, Tabela yakın mı: {IsSignNear}, Pozisyon: {SignPosition}");
        }
        catch (Exception e)
        {
            Debug.LogError($"WebSocket mesaj parse hatası: {e.Message}");
            LastReceivedCommand = "kirmizi isik";
            IsSignNear = false;
            SignPosition = null;
        }
    }

    byte[] CaptureCameraFrame()
    {
        RenderTexture rt = new RenderTexture(captureCamera.pixelWidth, captureCamera.pixelHeight, 24);
        captureCamera.targetTexture = rt;
        captureCamera.Render();
        RenderTexture.active = rt;
        Texture2D frame = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        frame.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        frame.Apply();
        captureCamera.targetTexture = null;
        RenderTexture.active = null;
        Destroy(rt);
        return frame.EncodeToJPG(75);
    }

    void Cleanup()
    {
        isRunning = false;
        try
        {
            stream?.Close();
            stream?.Dispose();
            client?.Close();
            client?.Dispose();
        }
        catch (Exception e)
        {
            Debug.LogError($"Kapatma hatası: {e.Message}");
        }
        Debug.Log("Bağlantı temizlendi.");
    }

    void OnDestroy()
    {
        Cleanup();
    }
}

[System.Serializable]
class MessageData
{
    public string sender;
    public string timestamp;
    public string type;
    public DataContent data;
}

[System.Serializable]
class DataContent
{
    public string object_name;
    public float confidence;
    public bool is_sign_near;
    public Position position;
}

[System.Serializable]
class Position
{
    public float x;
    public float y;
}