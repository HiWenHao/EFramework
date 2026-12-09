using Microsoft.CodeAnalysis;

namespace EasyFramework
{
    /// <summary>
    /// 所有 UI 相关诊断规则
    /// </summary>
    internal static class UiRules
    {
        // 一个面板实现了多种 IUiEnable 传参类型
        public static readonly DiagnosticDescriptor MultipleUiEnableVariants = new DiagnosticDescriptor(
            id: DiagnosticIds.MultipleUiEnableVariantsId,
            title: LC.Tr("UI 面板只能实现一种 IUiEnable 传参类型",
                "A UI view may implement only one IUiEnable variant"),
            messageFormat: LC.Tr(
                "类型 '{0}' 同时实现了多个 IUiEnable 变体 ({1})，一个 UI 面板只能实现其中一种",
                "Type '{0}' implements multiple IUiEnable variants ({1}); a UI view may implement only one"),
            category: "Usage",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        // 一个面板实现了多种 IUiDisable 传参类型
        public static readonly DiagnosticDescriptor MultipleUiDisableVariants = new DiagnosticDescriptor(
            id: DiagnosticIds.MultipleUiDisableVariantsId,
            title: LC.Tr("UI 面板只能实现一种 IUiDisable 传参类型",
                "A UI view may implement only one IUiDisable variant"),
            messageFormat: LC.Tr(
                "类型 '{0}' 同时实现了多个 IUiDisable 变体 ({1})，一个 UI 面板只能实现其中一种",
                "Type '{0}' implements multiple IUiDisable variants ({1}); a UI view may implement only one"),
            category: "Usage",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);
    }
}