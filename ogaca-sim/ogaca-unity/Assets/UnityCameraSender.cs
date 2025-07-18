using UnityEngine;
using System.Net.Sockets;
using System;
using System.Collections;
using VehicleControl; // Yeni: Namespace eklendi

public class UnityCameraSender : MonoBehaviour
{
    public Camera cam;
    public int width = 640;
    public int height = 480;

    private TcpClient client;
    private NetworkStream stream;
    private Texture2D texture;
    private RenderTexture renderTexture;

    private WheelController driveController;

    void Start()
    {
        if (cam == null)
        {
            Debug.LogError("Kamera atanmamış!");
            return;
        }

        driveController = FindObjectOfType<WheelController>();
        if (driveController == null)
        {
            Debug.LogError("WheelController bulunamadı!");
            return;
        }

        try
        {
            client = new TcpClient("127.0.0.1", 12346);
            stream = client.GetStream();

            texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            renderTexture = new RenderTexture(width, height, 24);

            StartCoroutine(SendImages());
            Debug.Log("LaneTracking sunucusuna bağlandı: 127.0.0.1:12346");
        }
        catch (Exception e)
        {
            Debug.LogError($"LaneTracking bağlantı hatası: {e.Message}");
        }
    }

    IEnumerator SendImages()
    {
        while (true)
        {
            yield return new WaitForEndOfFrame();

            cam.targetTexture = renderTexture;
            cam.Render();

            RenderTexture.active = renderTexture;
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            texture.Apply();

            cam.targetTexture = null;
            RenderTexture.active = null;

            byte[] jpgBytes = texture.EncodeToJPG();

            // Uzunluk bilgisini 4 byte olarak gönder
            byte[] lengthBytes = BitConverter.GetBytes(jpgBytes.Length);

            try
            {
                stream.Write(lengthBytes, 0, lengthBytes.Length);
                stream.Write(jpgBytes, 0, jpgBytes.Length);
            }
            catch (Exception e)
            {
                Debug.LogError($"Görüntü gönderme hatası: {e.Message}");
                yield break;
            }

            // Python’dan direksiyon komutu oku (4 byte int)
            byte[] response = new byte[4];
            try
            {
                int bytesRead = stream.Read(response, 0, 4);
                if (bytesRead == 4)
                {
                    int steering = BitConverter.ToInt32(response, 0);
                    driveController.SetSteering(steering);
                    // Yeni: Direksiyon açısını konsola yazdırma kaldırıldı
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"Direksiyon cevabı okuma hatası: {e.Message}");
                yield break;
            }
        }
    }

    void OnApplicationQuit()
    {
        try
        {
            stream?.Close();
            client?.Close();
        }
        catch (Exception e)
        {
            Debug.LogError($"Kapatma hatası: {e.Message}");
        }
    }
}