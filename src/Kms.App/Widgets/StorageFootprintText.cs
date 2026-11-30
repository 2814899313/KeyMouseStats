using System.Globalization;
using Kms.Storage.Footprint;

namespace Kms.App.Widgets;

internal static class StorageFootprintText
{
    public static string Name(StorageFootprintCategory category) => category switch
    {
        StorageFootprintCategory.Program => "程序本体",
        StorageFootprintCategory.Core => "核心统计",
        StorageFootprintCategory.Backup => "历史备份",
        _ => "配置与归档"
    };

    public static string Size(long bytes) => bytes switch
    {
        <= 0 => "0 KB",
        < 1024 => "< 1 KB",
        < 1024 * 1024 => (bytes / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB",
        < 1024L * 1024 * 1024 => (bytes / (1024d * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
        _ => (bytes / (1024d * 1024 * 1024)).ToString("0.00", CultureInfo.InvariantCulture) + " GB"
    };

    public static string Delta(long? bytes) => bytes switch
    {
        null => "—",
        0 => "0 MB",
        _ => (bytes > 0 ? "+" : "−") + Size(Math.Abs(bytes.Value))
    };
}
