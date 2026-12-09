using Microsoft.CodeAnalysis;

namespace EasyFramework
{
    /// <summary>
    /// 所有 EFC 注册相关诊断规则
    /// </summary>
    internal static class EfcRules
    {
        // IgnoreAutoRegister 类型同时标记为管理器
        public static readonly DiagnosticDescriptor IgnoreAutoRegisterManagerConflict = new DiagnosticDescriptor(
            id: DiagnosticIds.IgnoreAutoRegisterManagerConflictId,
            title: LC.Tr("IgnoreAutoRegister 类型不能标记为管理器",
                "An IgnoreAutoRegister type cannot be marked as a manager"),
            messageFormat: LC.Tr(
                "类型 '{0}' 同时标记了 [Manager] 和 [IgnoreAutoRegister]；" +
                "管理器必须注册进 EFC，请去掉其中一个",
                "Type '{0}' is marked with both [Manager] and [IgnoreAutoRegister]; " +
                "a manager must be registered in EFC, so remove one of them"),
            category: "Usage",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);
    }
}
