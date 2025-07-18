using UnityEngine;
using System.Net.Sockets;
using System.Threading;
using System;
using System.Collections.Concurrent;
using System.Text;
using VehicleControl;
using System.Collections;

public class StereoTcpClient : MonoBehaviour
{
    public Camera cam;
    [Header("Network Settings")]
    [SerializeField] private string serverIp = "127.0.0.1";
    [SerializeField] private int port = 5006;
    [Header("References")]
    [SerializeField] private WheelController wheelController;
    [Header("Capture Settings")]
    [SerializeField] private float captureInterval = 0.1f;

    private TcpClient client;
    private NetworkStream stream;
    private Thread clientThread;
    private volatile bool running = false;
    private RenderTexture rt;
    private Texture2D image;
    private ConcurrentQueue<byte[]> sendQueue = new ConcurrentQueue<byte[]>();
    private ConcurrentQueue<Action> mainThreadActions = new ConcurrentQueue<Action>();
    private float lastCaptureTime;

    void Start()
    {
        rt = new RenderTexture(320, 240, 24);
        image = new Texture2D(320, 240, TextureFormat.RGB24, false);
        running = true;

        if (wheelController == null)
        {
            wheelController = FindObjectOfType<WheelController>();
            if (wheelController == null)
            {
                mainThreadActions.Enqueue(() => Debug.LogError("WheelController bulunamadı! Lütfen Inspector'dan atayın veya sahneye ekleyin."));
                return;
            }
            else
            {
                mainThreadActions.Enqueue(() => Debug.Log("WheelController bulundu: " + wheelController.gameObject.name));
            }
        }

        clientThread = new Thread(ClientLoop);
        clientThread.IsBackground = true;
        clientThread.Start();

        StartCoroutine(CaptureImages());
    }

    void Update()
    {
        while (mainThreadActions.TryDequeue(out Action action))
        {
            action?.Invoke();
        }
    }

    IEnumerator CaptureImages()
    {
        while (running)
        {
            if (stream != null && client != null && client.Connected)
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                image.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                image.Apply();
                RenderTexture.active = null;
                cam.targetTexture = null;

                byte[] jpgData = image.EncodeToJPG(75);
                sendQueue.Enqueue(jpgData);
            }
            yield return new WaitForSeconds(captureInterval);
        }
    }

    void ClientLoop()
    {
        while (running)
        {
            try
            {
                if (client == null || !client.Connected)
                {
                    mainThreadActions.Enqueue(() => Debug.Log("TCP: Bağlantı kuruluyor..."));
                    client = new TcpClient();
                    var result = client.BeginConnect(serverIp, port, null, null);
                    bool success = result.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(5));

                    if (!success)
                    {
                        mainThreadActions.Enqueue(() => Debug.LogWarning("TCP: Bağlantı zaman aşımına uğradı."));
                        Thread.Sleep(3000);
                        continue;
                    }

                    client.EndConnect(result);
                    stream = client.GetStream();
                    mainThreadActions.Enqueue(() => Debug.Log("TCP: Bağlantı başarılı."));
                }

                while (client.Connected && running)
                {
                    if (sendQueue.TryDequeue(out byte[] data))
                    {
                        byte[] lengthBytes = BitConverter.GetBytes(data.Length);
                        stream.Write(lengthBytes, 0, lengthBytes.Length);
                        stream.Write(data, 0, data.Length);
                    }
                    else
                    {
                        Thread.Sleep(10);
                    }
                }
            }
            catch (Exception ex)
            {
                mainThreadActions.Enqueue(() => Debug.LogError("TCP Hatası: " + ex.Message));
                CleanupClient();
                Thread.Sleep(3000);
            }
        }
    }

    public void EngelleCarpisti()
    {
        mainThreadActions.Enqueue(() =>
        {
            Debug.Log("Araba engele çarptı, ani durma ve kaçınma manevrası başlatılıyor...");
            SendAvoidanceStep("AVOIDANCE");

            if (wheelController != null)
            {
                wheelController.InstantStop();
                wheelController.StartAvoidanceManeuver();
            }
            else
            {
                Debug.LogError("WheelController referansı eksik, ani durma ve kaçınma manevrası başlatılamadı!");
            }
        });
    }

    private void SendAvoidanceStep(string step)
    {
        if (client != null && client.Connected && stream != null)
        {
            try
            {
                string message = $"AVOIDANCE:{step};POS:{transform.position.x:F2},{transform.position.z:F2}\n";
                byte[] data = Encoding.ASCII.GetBytes(message);
                stream.Write(data, 0, data.Length);
                stream.Flush();
                mainThreadActions.Enqueue(() => Debug.Log($"Gönderildi: {message.Trim()}"));
            }
            catch (Exception e)
            {
                mainThreadActions.Enqueue(() => Debug.LogError($"Kaçınma sinyali gönderilemedi: {e.Message}"));
            }
        }
    }

    void OnApplicationQuit()
    {
        running = false;
        CleanupClient();
        if (clientThread != null && clientThread.IsAlive)
        {
            clientThread.Join(1000);
            if (clientThread.IsAlive)
            {
                mainThreadActions.Enqueue(() => Debug.LogWarning("TCP thread tam kapanmadı."));
            }
        }
    }

    private void CleanupClient()
    {
        try
        {
            if (stream != null)
            {
                stream.Close();
                stream = null;
            }
            if (client != null)
            {
                client.Close();
                client = null;
            }
        }
        catch (Exception e)
        {
            mainThreadActions.Enqueue(() => Debug.LogWarning("Cleanup hatası: " + e.Message));
        }
    }

    void OnDestroy()
    {
        running = false;
        CleanupClient();
        if (rt != null)
        {
            rt.Release();
        }
    }
}