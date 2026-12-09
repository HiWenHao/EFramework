using Microsoft.CodeAnalysis;

namespace EasyFramework
{
    /// <summary>
    /// 所有依赖相关诊断规则
    /// </summary>
    internal static class DependencyRules
    {
        // 自依赖错误
        public static readonly DiagnosticDescriptor SelfDependency = new DiagnosticDescriptor(
            id: DiagnosticIds.SelfDependencyId,
            title: LC.Tr("不能依赖自身", "Cannot depend on itself"),
            messageFormat: LC.Tr("类型 '{0}' 不能依赖自身", "Type '{0}' cannot depend on itself"),
            category: "Dependency",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        // 依赖循环
        public static readonly DiagnosticDescriptor CyclicDependency = new DiagnosticDescriptor(
            id: DiagnosticIds.CyclicDependencyId,
            title: LC.Tr("检测到循环依赖", "Cyclic dependency detected"),
            messageFormat: LC.Tr("循环依赖: {0}", "Cyclic dependency: {0}"),
            category: "Dependency",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        // 使用Get() 函数
        public static readonly DiagnosticDescriptor UseGetTypeInstead = new DiagnosticDescriptor(
            id: DiagnosticIds.UseGetTypeInsteadId,
            title: LC.Tr("不推荐使用 EF.Get()", "EF.Get() is not recommended"),
            messageFormat: LC.Tr("EF.Get() 不推荐使用，请改用 EF.GetType()",
                "EF.Get() is not recommended, use EF.GetType() instead"),
            category: "Usage",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: LC.Tr("将 EF.Get() 替换为 EF.GetType() 以获取类型信息.",
                "Replace EF.Get() with EF.GetType() to obtain type information."));
    }
}