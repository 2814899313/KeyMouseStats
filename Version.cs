// ============================================================================
//  键鼠统计 - 版本号单一来源  Version.cs
//
//  版本号只在这里定义一次:程序集属性、界面文字与 CI 校验都读它。
//
//  日常提交把变化写入 CHANGELOG.md 的「未发布」部分，正式发布时确定版本。
//  修复升补丁位，兼容的新功能升次版本，不兼容变更升主版本。
//  发布前整理同版本的 Changelog 摘要、日期与 docs/releases/ 技术说明。
//  CI 校验标签、摘要、说明和程序集版本；完整流程见 docs/releasing.md。
// ============================================================================

namespace KeyMouseStats
{
    internal static class BuildInfo
    {
        /// <summary>产品版本,例如 2.4.0。</summary>
        public const string Version = "3.7.1";
        /// <summary>程序集 / 文件版本,例如 2.4.0.0。</summary>
        public const string FileVersion = "3.7.1.0";
    }
}
