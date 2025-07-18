import socket
import struct
import cv2
import numpy as np
import logging

logging.basicConfig(level=logging.INFO, format='%(asctime)s - %(message)s')

TCP_IP = '0.0.0.0'
TCP_PORT = 6006  # Unity'nin bağlanacağı port

def recvall(sock, count):
    buf = b''
    while len(buf) < count:
        chunk = sock.recv(count - len(buf))
        if not chunk:
            return None
        buf += chunk
    return buf

def run_server():
    server_socket = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server_socket.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    server_socket.bind((TCP_IP, TCP_PORT))
    server_socket.listen(1)
    logging.info(f"TCP sunucu başlatıldı. Dinleniyor: {TCP_IP}:{TCP_PORT}")

    while True:
        logging.info("Bağlantı bekleniyor...")
        conn, addr = server_socket.accept()
        logging.info(f"Bağlandı: {addr}")

        try:
            while True:
                length_bytes = recvall(conn, 4)
                if not length_bytes:
                    logging.info("Bağlantı kapandı (uzunluk verisi gelmedi).")
                    break

                length = struct.unpack('I', length_bytes)[0]
                data = recvall(conn, length)
                if not data:
                    logging.info("Bağlantı kapandı (görüntü verisi gelmedi).")
                    break

                img_array = np.frombuffer(data, dtype=np.uint8)
                img = cv2.imdecode(img_array, cv2.IMREAD_COLOR)
                if img is None:
                    logging.warning("Görüntü çözülemedi.")
                    continue

                # İstersen işle ya da göster
                cv2.imshow("Gelen Görüntü", img)
                if cv2.waitKey(1) & 0xFF == 27:  # ESC basılırsa kapat
                    logging.info("ESC basıldı, çıkılıyor...")
                    conn.close()
                    server_socket.close()
                    cv2.destroyAllWindows()
                    return
        except Exception as e:
            logging.error(f"Hata: {e}")
        finally:
            conn.close()
            logging.info("Bağlantı kapandı, yeni bağlantı bekleniyor.")

if __name__ == "__main__":
    run_server()
