
"""Capture centered square ROI.
Save filenames as COLOR_STT.jpg.
Example: RED_001.jpg, RED_002.jpg...
"""

import argparse
import re
import os
import ctypes
from pathlib import Path

import cv2

# =====================================
# 1. THAM SO
# =====================================

p = argparse.ArgumentParser()

p.add_argument('--split', required=True,
               choices=['train', 'val', 'test'])

p.add_argument('--color', required=True,
               choices=['red', 'yellow', 'blue'])

p.add_argument('--camera', type=int, default=1)
p.add_argument('--roi', type=float, default=0.5)
p.add_argument('--data', default='dataset')

a = p.parse_args()

if not 0 < a.roi <= 1:
    p.error('roi must be in (0,1]')

# =====================================
# 2. TAO THU MUC LUU ANH
# =====================================

d = Path(a.data) / a.split / a.color
d.mkdir(parents=True, exist_ok=True)

# Ten mau viet hoa
prefix = a.color.upper()

# =====================================
# 3. TU DONG DANH SO FILE
# =====================================

pattern = re.compile(
    rf'^{prefix}_(\d+)\.jpg$',
    re.IGNORECASE
)

numbers = []

for file in d.iterdir():

    match = pattern.match(file.name)

    if match:
        numbers.append(int(match.group(1)))

# Bat dau tu so tiep theo
next_number = max(numbers, default=0) + 1

# =====================================
# 4. KHOI TAO CAMERA
# =====================================

cap = cv2.VideoCapture(a.camera, cv2.CAP_DSHOW)

cap.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
cap.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)

if not cap.isOpened():
    raise RuntimeError('Camera unavailable')

# Phat hien mot lan nhan Space tren Windows
get_key_state = (
    ctypes.windll.user32.GetAsyncKeyState
    if os.name == 'nt' else None
)

space_was_down = False

print('================================')
print('COLOR SORT - IMAGE CAPTURE')
print('Split:', a.split)
print('Color:', prefix)
print('Save folder:', d)
print('================================')

# =====================================
# 5. CHUONG TRINH CHUP ANH
# =====================================

try:

    while True:

        ok, frame = cap.read()

        if not ok:
            print('Cannot read camera')
            break

        h, w = frame.shape[:2]

        # Tao ROI hinh vuong o giua
        s = max(1, int(min(h, w) * a.roi))

        x = (w - s) // 2
        y = (h - s) // 2

        crop = frame[y:y+s, x:x+s].copy()

        # Ve khung ROI
        cv2.rectangle(
            frame,
            (x, y),
            (x+s-1, y+s-1),
            (0, 255, 0),
            2
        )

        # Ten file sap luu
        filename = f'{prefix}_{next_number:03d}.jpg'

        # Hien thi thong tin
        cv2.putText(
            frame,
            f'{a.split}/{prefix}',
            (10, 25),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.65,
            (0, 255, 0),
            2
        )

        cv2.putText(
            frame,
            f'NEXT: {filename}',
            (10, 55),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.60,
            (255, 255, 255),
            2
        )

        cv2.putText(
            frame,
            'SPACE: SAVE | Q: EXIT',
            (10, 85),
            cv2.FONT_HERSHEY_SIMPLEX,
            0.55,
            (0, 255, 255),
            2
        )

        cv2.imshow('COLOR SORT - CAPTURE', frame)

        key = cv2.waitKey(1) & 0xFF

        # Thoat
        if key in (ord('q'), 27):
            break

        # Phat hien canh nhan Space
        if get_key_state is not None:

            space_is_down = bool(
                get_key_state(0x20) & 0x8000
            )

            save_pressed = (
                space_is_down and not space_was_down
            )

            space_was_down = space_is_down

        else:
            save_pressed = (key == 32)

        # =================================
        # 6. LUU ANH
        # =================================

        if save_pressed:

            path = d / filename

            if cv2.imwrite(str(path), crop):

                print(f'SAVED: {filename}')

                next_number += 1

            else:

                raise RuntimeError(
                    f'Save failed: {path}'
                )

finally:

    cap.release()
    cv2.destroyAllWindows()

    print('Capture finished.')
