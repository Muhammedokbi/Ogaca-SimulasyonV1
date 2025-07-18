using UnityEngine;
using System.Collections.Generic;
using System;

public class DecisionMaker : MonoBehaviour
{
    public static DecisionMaker Instance;
    private string currentCommand = "go";
    private float steeringAngle = 100f;
    private List<Vector3> currentPath = new List<Vector3>();
    private Rigidbody vehicleRb;
    private Vector3? obstaclePosition;
    private WebSocketClient wsClient;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        vehicleRb = GetComponent<Rigidbody>();
        if (vehicleRb == null)
        {
            Debug.LogError("Rigidbody bileşeni eksik!");
            return;
        }
        wsClient = gameObject.AddComponent<WebSocketClient>();
        wsClient.ModuleName = "DecisionMaker";
        wsClient.OnMessageReceived += HandleMessage;
    }

    public void ReportCommand(string sender, string message)
    {
        try
        {
            Debug.Log($"[KARAR] {sender}: {message}");
            HandleMessage(message);
        }
        catch (Exception e)
        {
            Debug.LogError($"[HATA] Mesaj işleme hatası: {e.Message}");
        }
    }

    private void HandleMessage(string message)
    {
        try
        {
            var data = JsonUtility.FromJson<Message>(message);
            if (data == null || string.IsNullOrEmpty(data.sender))
            {
                Debug.LogError($"[HATA] Geçersiz mesaj: {message}");
                return;
            }

            if (data.data == null)
            {
                data.data = new Dictionary<string, object>();
            }

            switch (data.sender)
            {
                case "ImageProcessing":
                    HandleImageProcessing(data);
                    break;
                case "LaneTracking":
                    HandleLaneTracking(data);
                    break;
                case "ObstacleDetection":
                    HandleObstacleDetection(data);
                    break;
                case "MapPosition":
                    HandleMapPosition(data);
                    break;
                default:
                    Debug.LogWarning($"[UYARI] Bilinmeyen gönderici: {data.sender}");
                    break;
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[HATA] JSON parse hatası: {e.Message}, Mesaj: {message}");
        }

        UpdateVehicle();
    }

    private void HandleImageProcessing(Message data)
    {
        if (data.type == "ObjectDetected")
        {
            if (data.data.ContainsKey("object"))
            {
                string obj = data.data["object"] as string;
                if (obj == "kirmizi isik" || obj == "durak")
                {
                    currentCommand = "stop";
                    SendToModule("MapPosition", JsonUtility.ToJson(new Message
                    {
                        sender = "DecisionMaker",
                        type = "ObjectPosition",
                        data = data.data
                    }));
                }
                else if (obj == "yesil isik")
                {
                    currentCommand = "go";
                }
                else if (obj == "sari isik")
                {
                    currentCommand = "prepare";
                }
            }
        }
    }

    private void HandleLaneTracking(Message data)
    {
        if (data.type == "SteeringAngle")
        {
            if (data.data.ContainsKey("steering"))
            {
                string steeringStr = data.data["steering"] as string;
                if (float.TryParse(steeringStr, out float steering))
                {
                    steeringAngle = steering;
                    Debug.Log($"[LaneTracking] Direksiyon açısı güncellendi: {steering}");
                }
                else
                {
                    Debug.LogWarning($"[UYARI] Geçersiz direksiyon açısı: {steeringStr}");
                }
            }
            else
            {
                Debug.LogWarning("[UYARI] Direksiyon açısı eksik");
            }
        }
    }

    private void HandleObstacleDetection(Message data)
    {
        if (data.type == "ObstacleDetected")
        {
            if (data.data.ContainsKey("position"))
            {
                var posDict = data.data["position"] as Dictionary<string, object>;
                if (posDict != null && posDict.ContainsKey("x") && posDict.ContainsKey("z"))
                {
                    obstaclePosition = new Vector3(
                        float.Parse(posDict["x"] as string),
                        0,
                        float.Parse(posDict["z"] as string)
                    );
                    SendToModule("MapPosition", JsonUtility.ToJson(new Message
                    {
                        sender = "DecisionMaker",
                        type = "ObstaclePosition",
                        data = data.data
                    }));
                }
            }
        }
    }

    private void HandleMapPosition(Message data)
    {
        if (data.type == "PathUpdate")
        {
            currentPath.Clear();
            if (data.data.ContainsKey("path"))
            {
                var pathList = data.data["path"] as List<object>;
                if (pathList != null)
                {
                    foreach (var pointObj in pathList)
                    {
                        var point = pointObj as Dictionary<string, object>;
                        if (point != null && point.ContainsKey("x") && point.ContainsKey("z"))
                        {
                            currentPath.Add(new Vector3(
                                float.Parse(point["x"] as string),
                                transform.position.y,
                                float.Parse(point["z"] as string)
                            ));
                        }
                    }
                    Debug.Log($"[MapPosition] Yeni yol alındı: {currentPath.Count} nokta");
                }
            }
        }
    }

    private void SendToModule(string module, string message)
    {
        wsClient.SendMessage(message);
    }

    private void UpdateVehicle()
    {
        if (currentCommand == "stop" || currentCommand == "prepare")
        {
            vehicleRb.velocity = Vector3.zero;
            return;
        }

        if (currentCommand == "go")
        {
            // Şerit takibi için direksiyon açısını kullan
            float steerFactor = (steeringAngle - 100f) / 100f; // 0-200 aralığını normalize et (-1 to 1)
            float steerSpeed = 50f; // Direksiyon hassasiyeti
            transform.Rotate(0, steerFactor * steerSpeed * Time.deltaTime, 0);

            // Yol planlama varsa, hedef noktaya yönel
            if (currentPath.Count > 0)
            {
                Vector3 target = currentPath[0];
                Vector3 direction = (target - transform.position).normalized;
                float distance = Vector3.Distance(transform.position, target);

                // Hedefe ulaşıldıysa, listeden çıkar
                if (distance < 1f)
                {
                    currentPath.RemoveAt(0);
                    Debug.Log($"[MapPosition] Hedef noktaya ulaşıldı, kalan noktalar: {currentPath.Count}");
                }

                // Şerit takibiyle uyumlu hız ve yön
                float speed = 5f;
                Vector3 desiredVelocity = direction * speed;
                // Şerit takibini dikkate alarak yönü düzelt
                desiredVelocity = Vector3.Lerp(transform.forward, direction, 0.5f) * speed;
                vehicleRb.velocity = desiredVelocity;

                // Aracın rotasyonunu hedefe doğru yumuşat
                Quaternion targetRotation = Quaternion.LookRotation(direction);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.deltaTime * 2f);
            }
            else
            {
                // Yol planı yoksa sadece şerit takibine göre ilerle
                float speed = 5f;
                vehicleRb.velocity = transform.forward * speed;
            }
        }
    }

    [System.Serializable]
    private class Message
    {
        public string sender;
        public string type;
        public Dictionary<string, object> data;
    }
}