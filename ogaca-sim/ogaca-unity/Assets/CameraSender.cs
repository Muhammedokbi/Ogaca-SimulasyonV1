using System;
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Threading.Tasks;
using UnityEngine;

public class CameraSender : MonoBehaviour
{
    public string serverIp = "127.0.0.1";
    public int serverPort = 6006;

    private TcpClient client;
    private NetworkStream stream;
    private Camera cam;
    private bool isConnected = false;

    private ConcurrentQueue<byte[]> sendQueue = new ConcurrentQueue<byte[]>();

    void Start()
    {
        cam = GetComponent<Camera>();
        ConnectToServer();
    }

    void Update()
    {
        if (!isConnected) return;

        // Kamera görüntüsünü ana thread'de yakala
        RenderTexture rt = new RenderTexture(640, 480, 24);
        cam.targetTexture = rt;
        Texture2D tex = new Texture2D(640, 480, TextureFormat.RGB24, false);

        cam.Render();
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, 640, 480), 0, 0);
        tex.Apply();

        cam.targetTexture = null;
        RenderTexture.active = null;
        Destroy(rt);

        // JPG olarak byte dizisine dönüştür
        byte[] jpgBytes = tex.EncodeToJPG(70);

        // Kuyruğa ekle (async gönderim için)
        sendQueue.Enqueue(jpgBytes);

        Destroy(tex);
    }

    async void ConnectToServer()
    {
        try
        {
            client = new TcpClient();
            await client.ConnectAsync(serverIp, serverPort);
            stream = client.GetStream();
            isConnected = true;
            Debug.Log("Sunucuya bağlandı.");

            await Task.Run(() => SendLoop());
        }
        catch (Exception e)
        {
            Debug.LogError("Bağlantı hatası: " + e.Message);
        }
    }

    async Task SendLoop()
    {
        while (isConnected && client.Connected)
        {
            if (sendQueue.TryDequeue(out byte[] data))
            {
                try
                {
                    byte[] lengthPrefix = BitConverter.GetBytes(data.Length);
                    await stream.WriteAsync(lengthPrefix, 0, lengthPrefix.Length);
                    await stream.WriteAsync(data, 0, data.Length);
                    await stream.FlushAsync();
                }
                catch (Exception e)
                {
                    Debug.LogError("Gönderim hatası: " + e.Message);
                    isConnected = false;
                    client.Close();
                }
            }
            else
            {
                await Task.Delay(5); // Kuyruk boşsa biraz bekle
            }
        }
    }

    private void OnApplicationQuit()
    {
        isConnected = false;
        stream?.Close();
        client?.Close();
    }
}
