# DPS 历史参考冻结集

```mermaid
flowchart LR
    Archive[RC3 冻结工件] --> Visual[视觉复刻参考]
    Archive --> History[迁移与历史追踪]
    Archive -. 不覆盖 .-> Canonical[当前 PRD / SAD / Contract]
```

`reference/prototype/rc3/` 是只读历史原型，不参与 Production Runtime，也不是业务事实源。其 Markdown、截图与脚本保留原貌，因此不适用当前 canonical 文档表达检查。

## 冻结完整性

| 项目 | 值 |
|---|---|
| 文件数量 | 69 |
| 总大小 | 11,084,672 bytes |
| 原始 Manifest | `prototype/rc3/FILE_MANIFEST.sha256`，68 条记录 |
| 原始 Manifest SHA256 | `14621653f83fed32c000092d2e36b2cffd58a913cb8b8aa3ad0685671e4321a2` |
| 独立 Manifest | `manifests/rc3-reference.sha256`，覆盖全部 69 个文件 |

`.tmp/1786172709550_d.png` 未重复迁入；其内容与 `prototype/rc3/assets/plant-layout-reference.png` 相同，SHA256 为 `7611b4e3a2e6395f7a79eed9ed7a9d54d3a152d86f788311da9f9179234f6234`。

## 使用边界

- RC3 PRD、HTML 与截图仅用于历史追踪、视觉复刻和迁移验收。
- 当前业务语义服从 [文档地图](../docs/README.md) 与 [机器 Contract](../contracts/README.md)。
- 不得从 RC3 演示值推导现场 IP、Port、NodeId、坐标、公差或安全参数。
- 修改冻结集会破坏 Manifest Evidence；如确需更新，应创建新的版本化参考集。

## 完整性验证

```powershell
pwsh -NoProfile -File .\reference\scripts\Verify-Rc3Reference.ps1
```

验证脚本检查文件数量、总大小、独立 Manifest 覆盖、原始 Manifest 固定 Hash 与每条记录的 SHA256。
