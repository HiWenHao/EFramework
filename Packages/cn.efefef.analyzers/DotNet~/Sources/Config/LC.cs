using System.Globalization;

namespace EasyFramework
{
    /// <summary>
    /// 诊断文案本地化：系统显示语言为中文时用中文，其余一律英文。
    /// <para>用 InstalledUICulture（操作系统显示语言）而不是 CurrentUICulture：
    /// 后者会被 Rider / Unity 自身的语言设置覆盖，与“系统语言”不一致。</para>
    /// <para>文案在进程内只判定一次，切换系统语言后需重启 Unity / IDE。</para>
    /// </summary>
    internal static class LC
    {
        private static readonly bool UseChinese =
            CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "zh";

        internal static string Tr(string chinese, string english) => UseChinese ? chinese : english;
    }
}