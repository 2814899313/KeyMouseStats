# 发布指南

普通提交、源码版本和 GitHub Release 是三件不同的事。日常变更记入 [Changelog](../CHANGELOG.md) 的「未发布」，正式发布时把上一次下载版之后的全部改动整理为一个版本摘要。

## 文档分工

| 位置 | 内容 |
|---|---|
| `README.md` | 产品说明、稳定的最新正式版下载入口 |
| `CHANGELOG.md` | 用户可见的更新摘要，正式版本带发布日期 |
| `docs/releases/README.md` | 实际下载版本、预发布与源码阶段记录的索引 |
| `docs/releases/v<版本>.md` | 对应版本的技术细节、升级限制与验证 |
| GitHub Release 正文 | 从 Changelog 自动生成的下载表、更新摘要和技术说明链接 |
| `docs/history/` | 历史研究、实施、阶段验收与完整开发记录 |

修复升补丁位，兼容的新功能升次版本，不兼容变化升主版本。文档整理和普通源码提交无需单独发一个版本。

## 本地预览

在仓库根目录执行，不需要 GitHub 登录，也不会上传文件：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\prepare-release.ps1 -Preview
```

输出为 `artifacts/release/release-body.md`。如果当前版本还在「未发布」，预览包含该区全部待交付内容；若已整理为带日期的正式版摘要，则使用该版本一节。相对文档链接会转换为该标签下的 GitHub 链接。

## 正式发布

1. 在 `src/V3/App/Version.cs` 确定 `Version` 与 `FileVersion`；后者必须为前者加 `.0`。
2. 把所有待交付改动合并成 Changelog 的一节，格式为 `## [3.7.2](https://github.com/2814899313/KeyMouseStats/releases/tag/v3.7.2) · YYYY-MM-DD`。顶部可保留空的「未发布」，不保留本版的待发布文案。
3. 整理 `docs/releases/v3.7.2.md`，写明升级方式、限制与实际验证。更新版本索引，把本次发布和所含源码阶段记录对应起来；核对日期使用 UTC。
4. 运行 `tools/prepare-release.ps1 -Tag v3.7.2`，再按 [V3 验收指南](planning/v3-release-acceptance.md) 完成构建、逻辑检查与所需人工验收。
5. 提交后，从该提交创建并推送 `v3.7.2` 标签。标签触发发布工作流，测试或版本校验失败均停止。

版本号仅为示例。元数据校验只验证一致性，不代替实际测试或人工验收。

## 下载附件

发布只提供 `KeyMouseStats.exe`、`KeyMouseStats.Clean.exe` 与 `SHA256SUMS.txt`。两个 EXE 的文件名保持稳定，README 的 `releases/latest/download/...` 链接继续有效；GitHub 的 `Source code` 附件是平台自动提供的源码归档。

发布工作流只接受不带预发布后缀的 V3 标签，缺少 Changelog 摘要或技术说明会报错。普通构建上传的 `KeyMouseStats-ci-<提交>` 属于开发验证产物，保留 14 天。

V4 由 [v4 分支](https://github.com/2814899313/KeyMouseStats/tree/v4) 的独立工作流管理，维持 Pre-release 标记，不进入正式版下载入口。

## 修订历史发布说明

修正文案时保留原标签与二进制，不重新打标签或覆盖 EXE。可先把修订正文生成到本地，审核后只更新对应 Release 的标题和正文。补写累计更新时以两次实际发布之间的源码差异为依据；没有独立 Release 的源码版本继续保留为阶段记录。
