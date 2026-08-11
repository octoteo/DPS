# 18 · CAD Anchor Map

本文件用于后续 WPF/SVG/Three.js 共用物理布局模型。

```text
REFERENCE 1973 x 532

UPSTREAM
NG_LINE        118,130,154,45
UP_LEFT        271,126,47,250
UP_TOP         324,49,349,48
UP_RIGHT       624,82,48,199
TURN           271,244,47,38
DESC_LIFT      260,290,66,71
INFEED         271,369,47,163
MAIN_LIFT      659,226,64,60

MAIN CELL
FRAME          725,130,796,243
CONVEYOR       724,236,1005,48
MANUAL_ZONE    1558,107,415,238
PICK_FOOTPRINT 1138,236,84,48

PALLETS
START_X        754
PITCH_X        74.5
SIZE           60 x 72
TOP_Y          151
BOTTOM_Y       288
COUNT          20
```

这些值是原图像素坐标锚点。若后续取得正式CAD/DWG机械坐标，应进行受控替换并保留映射版本；不得无记录地改动运行布局。
