import asyncio
import websockets
import socket
import struct
import cv2
import numpy as np
import json
import logging
from datetime import datetime

logging.basicConfig(
    level=logging.INFO,
    format='%(asctime)s - %(levelname)s - %(message)s',
    handlers=[
        logging.FileHandler('lane_tracking.log'),
        logging.StreamHandler()
    ]
)

CONFIG = {
    'WEBSOCKET_URL': 'ws://127.0.0.1:8765',
    'TCP_HOST': '0.0.0.0',
    'TCP_PORT': 12346,
    'ROI_HEIGHT': 120,
    'LINE_LENGTH': 40,
    'STEERING_SMOOTHING_FACTOR': 0.7,
    'FRAME_WIDTH': 640
}

last_steering_front = None
last_steering_rear = None
fixed_steering_mode = False
fixed_steering_state = "off"

async def send_message(websocket, message):
    try:
        await websocket.send(json.dumps(message))
        logging.info(f"Gönderildi: {message}")
    except Exception as e:
        logging.error(f"Mesaj gönderme hatası: {e}")

def get_roi(frame, roi_height):
    if frame is None or frame.shape[0] < roi_height:
        logging.error("Geçersiz çerçeve veya ROI yüksekliği")
        return None
    return frame[frame.shape[0] - roi_height:frame.shape[0], 0:frame.shape[1]]

def preprocess_roi(roi):
    try:
        hsv = cv2.cvtColor(roi, cv2.COLOR_BGR2HSV)
        lower_white = np.array([0, 0, 180])
        upper_white = np.array([180, 40, 255])
        mask = cv2.inRange(hsv, lower_white, upper_white)
        return mask
    except Exception as e:
        logging.error(f"ROI ön işleme hatası: {e}")
        return None

def split_rois(binary, width):
    mid = width // 4
    left_roi = binary[:, 0:mid]
    right_roi = binary[:, 3*mid:4*mid]
    return left_roi, right_roi

def get_max_white_x(roi_hist):
    hist = np.sum(roi_hist, axis=0)
    return np.argmax(hist)

def calculate_rear_steering(front_steering):
    rear_steering = max(-100, min(100, -front_steering))
    return rear_steering

def draw_vectors(frame, left_pt, right_pt, line_len):
    global last_steering_front, last_steering_rear, fixed_steering_mode, fixed_steering_state
    try:
        left_vec_end = (left_pt[0], left_pt[1] - line_len)
        right_vec_end = (right_pt[0], right_pt[1] - line_len)
        cv2.line(frame, left_pt, left_vec_end, (255, 0, 0), 4)
        cv2.line(frame, right_pt, right_vec_end, (0, 0, 255), 4)

        middle_pt = ((left_pt[0] + right_pt[0]) // 2, (left_pt[1] + right_pt[1]) // 2)
        middle_vec_end = (middle_pt[0], middle_pt[1] - line_len)
        cv2.line(frame, middle_pt, middle_vec_end, (0, 255, 0), 4)

        bottom_center = (frame.shape[1] // 2, frame.shape[0])
        ref_aligned = (middle_pt[0], bottom_center[1] - 30)
        cv2.line(frame, bottom_center, ref_aligned, (0, 255, 255), 4)

        if fixed_steering_mode:
            if fixed_steering_state == "plus_90":
                steering_front = 90
                steering_rear = 90
            elif fixed_steering_state == "minus_90":
                steering_front = -90
                steering_rear = -90
            elif fixed_steering_state == "custom_75":
                steering_front = 90
                steering_rear = -90
            last_steering_front = steering_front
            last_steering_rear = steering_rear
        else:
            offset_x = middle_pt[0] - bottom_center[0]
            steering_front = (offset_x * 100) // (frame.shape[1] // 2)
            steering_front = max(-100, min(100, steering_front))

            if last_steering_front is None:
                last_steering_front = steering_front
            steering_front = int(CONFIG['STEERING_SMOOTHING_FACTOR'] * steering_front +
                                 (1 - CONFIG['STEERING_SMOOTHING_FACTOR']) * last_steering_front)
            last_steering_front = steering_front

            steering_rear = calculate_rear_steering(steering_front)
            if last_steering_rear is None:
                last_steering_rear = steering_rear
            steering_rear = int(CONFIG['STEERING_SMOOTHING_FACTOR'] * steering_rear +
                                (1 - CONFIG['STEERING_SMOOTHING_FACTOR']) * last_steering_rear)
            last_steering_rear = steering_rear

        def draw_steering_bar(center_x, center_y, value, label):
            bar_width = 200
            bar_height = 20
            max_offset = 100
            normalized = value

            cv2.rectangle(frame, (center_x - bar_width // 2, center_y - bar_height // 2),
                          (center_x + bar_width // 2, center_y + bar_height // 2), (50, 50, 50), -1)

            if normalized >= 0:
                bar_end = center_x + int((normalized / max_offset) * (bar_width // 2))
                cv2.rectangle(frame, (center_x, center_y - bar_height // 2),
                              (bar_end, center_y + bar_height // 2), (0, 255, 0), -1)
            else:
                bar_end = center_x + int((normalized / max_offset) * (bar_width // 2))
                cv2.rectangle(frame, (bar_end, center_y - bar_height // 2),
                              (center_x, center_y + bar_height // 2), (0, 255, 0), -1)

            cv2.putText(frame, f"{label}: {normalized:+}", (center_x - bar_width // 2, center_y - 10),
                        cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 2)

        draw_steering_bar(320, 50, steering_front, "On Direksiyon")
        draw_steering_bar(320, 90, steering_rear, "Arka Direksiyon")

        return steering_front, steering_rear
    except Exception as e:
        logging.error(f"Vektör çizme hatası: {e}")
        return (last_steering_front if last_steering_front is not None else 0), (last_steering_rear if last_steering_rear is not None else 0)

async def lane_tracking_server():
    global fixed_steering_mode, fixed_steering_state
    fixed_steering_state = "off"
    try:
        async with websockets.connect(CONFIG['WEBSOCKET_URL']) as websocket:
            with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as server:
                server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
                server.bind((CONFIG['TCP_HOST'], CONFIG['TCP_PORT']))
                server.listen(1)
                logging.info(f"Python sunucusu başlatıldı: {CONFIG['TCP_HOST']}:{CONFIG['TCP_PORT']}")

                while True:
                    try:
                        conn, addr = server.accept()
                        logging.info(f"Bağlandı: {addr}")
                        with conn:
                            while True:
                                try:
                                    length_data = conn.recv(4)
                                    if not length_data:
                                        break
                                    length = struct.unpack('<I', length_data)[0]

                                    data = b''
                                    while len(data) < length:
                                        packet = conn.recv(length - len(data))
                                        if not packet:
                                            break
                                        data += packet

                                    nparr = np.frombuffer(data, np.uint8)
                                    frame = cv2.imdecode(nparr, cv2.IMREAD_COLOR)
                                    if frame is None:
                                        logging.warning("Geçersiz çerçeve alındı")
                                        continue

                                    roi = get_roi(frame, CONFIG['ROI_HEIGHT'])
                                    if roi is None:
                                        continue
                                    binary = preprocess_roi(roi)
                                    if binary is None:
                                        continue
                                    left_roi, right_roi = split_rois(binary, frame.shape[1])
                                    left_x = get_max_white_x(left_roi)
                                    right_x = get_max_white_x(right_roi)
                                    left_pt = (left_x, frame.shape[0] - 60)
                                    right_pt = (right_x + (frame.shape[1] * 3) // 4, frame.shape[0] - 60)
                                    steering_front, steering_rear = draw_vectors(frame, left_pt, right_pt, CONFIG['LINE_LENGTH'])

                                    cv2.imshow("Şerit Takibi", frame)
                                    key = cv2.waitKey(1)
                                    if key == ord('q'):
                                        fixed_steering_mode = True
                                        fixed_steering_state = "plus_90"
                                        logging.info("Sabit direksiyon modu aktif: +90")
                                    elif key == ord('e'):
                                        fixed_steering_mode = True
                                        fixed_steering_state = "minus_90"
                                        logging.info("Sabit direksiyon modu aktif: -90")
                                    elif key == ord('f'):
                                        fixed_steering_mode = True
                                        fixed_steering_state = "custom_75"
                                        logging.info("Sabit direksiyon modu aktif: ön +75, arka -75")
                                    elif key == ord('r'):
                                        fixed_steering_mode = False
                                        fixed_steering_state = "off"
                                        logging.info("Normal şerit takibi moduna dönüldü")

                                    message = {
                                        "sender": "LaneTracking",
                                        "type": "SteeringAngle",
                                        "data": {
                                            "front_steering": str(steering_front),
                                            "rear_steering": str(steering_rear)
                                        },
                                        "timestamp": datetime.now().isoformat()
                                    }
                                    await send_message(websocket, message)

                                    conn.send(struct.pack('<i', steering_front))

                                except Exception as e:
                                    logging.error(f"İşlem hatası: {e}")
                                    break
                    except Exception as e:
                        logging.error(f"Bağlantı hatası: {e}")
                        await asyncio.sleep(1)
    except Exception as e:
        logging.error(f"WebSocket bağlantı hatası: {e}")
    finally:
        cv2.destroyAllWindows()

if __name__ == "__main__":
    try:
        asyncio.run(lane_tracking_server())
    except KeyboardInterrupt:
        logging.info("Sunucu durduruldu.")
    except Exception as e:
        logging.error(f"Sunucu hatası: {e}")