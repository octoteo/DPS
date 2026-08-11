# DPS · 多麦智能码垛系统 V2.7.0-RC3

## 定位

本交付物是基于 **V2.6.0 原型母版**演进的生产级可交互前端原型。它不是测试驾驶器，也不是需求流程图；页面、导航、状态、表格、配方工作区、2D/3D布局和工程HMI按未来 .NET 10 WPF 正式程序的前端形态设计。

业务基线：已批准 `PRD v1.3.0`。

## 运行

直接打开 `index.html`。默认账号用于本地原型评审：

- 账号：`admin`
- 密码：`12345678`

生产实现不得沿用该演示凭据。

## RC3 重点

- V2.6 Shell、视觉密度、导航与工作站交互连续保留。
- “产品”重构为“物料”；成品物料与包装物料均为 Material。
- 包装物料维护 L/W/H；配方维护包装成品单元标称重量、层数、LayerPattern、LayerRule。
- ProductionPallet 绑定 Published RecipeVersion；PalletStation 不永久绑定配方。
- S1：CAMERA-01 + SCALE-01 → CONTINUE / NG；PLC执行物理动作。
- S2：CAMERA-02 → UPPER / LOWER；禁止在此提前生成最终托盘、层、箱位和 XYZR。
- 最终托盘、Layer、BoxIndex、XYZR 只在 Pick Point 1 / 2 到箱后计算。
- 2D 使用现场原图 `1973 × 532` 坐标系数字化复刻，并提供“图纸对照”。
- 3D 使用与2D同一 PlantLayoutModel：Three.js 为主渲染路径，内置V2.6 WebGL为离线回退；两者使用相同CAD平面锚点。
- 3D 中 UPPER / LOWER 按不同 Y 高度表达；平面投影保持和2D/CAD一致。

## 2D / 3D 布局真值

物理位置以 `assets/plant-layout-reference.png` 为参考真值；业务语义以批准PRD为真值。现场图里的旧文字若与已批准业务语义冲突，保持设备物理位置，但不恢复已被新需求覆盖的旧业务逻辑。

## Three.js 说明

RC3 的 Three.js 路径固定为 `0.160.1`，按需加载。当前交付环境无法将外部依赖下载为本地 vendor 文件，因此包内保留 CAD 同源的内置 WebGL 回退。正式离线部署/WPF WebView承载前，应将固定版本 Three.js 作为本地静态资产随安装包交付，不依赖现场互联网。

## 验证边界

本包已执行：HTML内联JS语法检查、Chromium 1920×1080 / 1366×768 的2D布局渲染、CAD叠加、聚焦视图、页面运行错误检查。当前执行环境没有可用WebGL上下文且阻止外部Three.js，因此没有把本机截图冒充Three.js运行证据。

真实 Windows WPF、PLC OPC UA、相机/秤TCP、机器人、机械可达性、安全回路、FAT/HIL/SAT 仍需后续正式工程验证。
