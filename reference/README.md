# DPS Reference 冻结归档

本目录保存迁移输入和验收证据，不参与 Production Runtime，也不是业务事实来源。

## RC3 冻结集

- 归档目录：`prototype/rc3/`
- 迁移来源：`D:\Dev\Domec\dps-front\reference\prototype`
- 文件数量：69
- 总大小：11,084,672 bytes
- 原始 manifest：`prototype/rc3/FILE_MANIFEST.sha256`
- 原始 manifest 记录数：68（按原设计不包含 manifest 自身）
- 原始 manifest SHA256：`14621653f83fed32c000092d2e36b2cffd58a913cb8b8aa3ad0685671e4321a2`
- 独立 manifest：`manifests/rc3-reference.sha256`，覆盖包括原始 manifest 在内的全部 69 个文件

2026-08-11 迁移核验确认：源与目标相对路径集合相同，69 个文件逐文件 SHA256 相同，原始 manifest 的 68 条记录全部通过验证。

`.tmp/1786172709550_d.png` 没有重复迁入。它与 `prototype/rc3/assets/plant-layout-reference.png` 内容相同，SHA256 均为 `7611b4e3a2e6395f7a79eed9ed7a9d54d3a152d86f788311da9f9179234f6234`。

## 基线语义

RC3 HTML、截图、验证脚本及其中的 PRD v1.3.0 仅用于历史追踪、视觉复刻和迁移验收。业务语义仍服从仓库 `docs/` 下的新 PRD、SAD 和 Device Communication 文档；不得从 RC3 演示值推导现场配置。

## 完整性验证

在仓库根目录执行独立验证：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\reference\scripts\Verify-Rc3Reference.ps1
```

迁移期间同时与旧目录逐文件比对：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\reference\scripts\Verify-Rc3Reference.ps1 `
  -SourceRoot 'D:\Dev\Domec\dps-front\reference\prototype'
```

脚本同时验证：

1. 目标目录恰好包含 69 个文件和 11,084,672 bytes；
2. 独立 manifest 恰好覆盖全部 69 个目标文件；
3. 原始 manifest 的 SHA256 固定，且其中 68 条记录全部有效；
4. 提供 `-SourceRoot` 时，源与目标的路径、大小和 SHA256 全部一致。

## 迁移保留策略

旧目录 `D:\Dev\Domec\dps-front` 在新仓库完成首个验证 commit 前必须完整保留，包括其 `.git`、`.tmp` 和未跟踪文件。首个验证 commit 至少应包含本冻结归档、两个 manifest 和验证脚本，并留下验证成功证据。迁移过程不得把旧 `.git` 复制到本仓库，也不得通过覆盖方式解决哈希冲突。
