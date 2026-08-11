# 17 · RC3 验证记录

## 静态验证

- `index.html` 主内联脚本提取后执行 `node --check`：PASS。
- 现场图资源存在：`assets/plant-layout-reference.png`。
- 2D `viewBox` / `PlantLayoutModel` 基线：1973×532。
- 2D 与 3D 共用同一组 CAD 锚点与像素→世界坐标变换；不维护第二套“凭视觉调整”的空间坐标。
- 主物流箭头、框架和轨道设为非点击覆盖层，设备/工位对象保持独立命中区域。

## Chromium 运行验证

实际执行视口：

- 1920×1080
- 1366×768

布局验证：

- 登录与布局页面加载；
- 2D全线；
- S1聚焦；
- S2聚焦；
- 码垛核心聚焦；
- CAD图纸叠加；
- Runtime page error = 0；
- Console error/warning = 0（2D验证路径）。

生产UI巡检：

- 实际遍历 22 个业务页面，全部成功渲染；
- 正常业务页面未发现 `SIMULATION`、`TODO_SITE_CONFIRMATION`、`场景注入`、`单步推进`、`注入来箱请求`、`应用握手场景` 等研发/测试控制文案；
- S1 SVG对象点击详情：PASS；
- CAD图纸对照开关：PASS；
- 码垛核心聚焦 `viewBox` 切换：PASS；
- UI巡检总结果：PASS。

机器可读结果：

- `validation/browser-smoke-rc3.json`
- `validation/production-ui-smoke-rc3.json`

截图见 `validation-screenshots/rc3/`；V2.6母版截图已归档到 `validation-screenshots/v26-baseline/`。

## 3D验证边界

RC3 已实现：

- Three.js 主加载路径；
- `V27ThreePlantScene`；
- 与2D一致的CAD坐标变换；
- UPPER/LOWER高度分层；
- Pick Point 1 / Robot 1、Pick Point 2 / Robot 2 空间对应；
- 20托盘、主输送、前处理、S1、S2、提升机构、人工区域同源建模；
- 顶视 / 前视 / 侧视 / 生产视角；
- Raycaster对象选择；
- 外部Three.js不可用时，使用CAD同源的内置WebGL fallback，而不是旧抽象码垛模型。

但本次 Linux Chromium 执行环境中 `canvas.getContext('webgl') == null`，同时外部资源加载受环境限制。因此 **不把** `layout_3d_unavailable_fallback.png` 声明为 Three.js 运行验收证据。

正式3D验收应在目标 Windows 浏览器或后续 WPF 3D 承载环境执行，并验证：Three.js本地资产、WebGL/GPU能力、顶/前/侧/生产视角、对象点击、2D顶视投影一致性、DPI、长稳和GPU占用。

## 尚未覆盖

本验证不代表：

- .NET 10 WPF Restore / Build / Test / Publish；
- Windows目标一体机手工UI验收；
- 真实OPC UA节点联调；
- CAMERA-01 / CAMERA-02 / SCALE-01真实TCP厂家协议；
- 机器人、机械、安全PLC、FAT / HIL / SAT。
