using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace EasyFramework
{
    /// <summary>
    /// EFC 注册约束：标记 <c>[IgnoreAutoRegister]</c> 的类型不进注册表，
    /// 而 <c>[Manager]</c> 依赖注册表完成 Init/Quit，两者不能同时标在同一个类上。
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public class EFIgnoreAutoRegisterAnalyzer : DiagnosticAnalyzer
    {
        // 按全名匹配，不引用 EF.Core 程序集
        private const string IgnoreAutoRegisterAttributeName = "EasyFramework.IgnoreAutoRegisterAttribute";
        private const string ManagerAttributeName = "EasyFramework.ManagerAttribute";

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
            ImmutableArray.Create(EfcRules.IgnoreAutoRegisterManagerConflict);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();

            context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
        }

        private static void AnalyzeType(SymbolAnalysisContext context)
        {
            var type = (INamedTypeSymbol)context.Symbol;
            if (type.TypeKind != TypeKind.Class)
                return;

            // EFC 用 Attribute.IsDefined(type, typeof(ManagerAttribute), false) 判定管理器，只认直接标注
            AttributeData managerAttribute = type.GetAttributes()
                .FirstOrDefault(a => a.AttributeClass?.ToString() == ManagerAttributeName);
            if (managerAttribute == null)
                return;

            if (!HasIgnoreAutoRegister(type))
                return;

            Location location = managerAttribute.ApplicationSyntaxReference
                                    ?.GetSyntax(context.CancellationToken).GetLocation()
                                ?? type.Locations.FirstOrDefault()
                                ?? Location.None;

            context.ReportDiagnostic(Diagnostic.Create(EfcRules.IgnoreAutoRegisterManagerConflict, location, type.Name));
        }

        // EFC 判定 IgnoreAutoRegister 时 inherit 为 true，基类标注对派生类同样生效
        private static bool HasIgnoreAutoRegister(INamedTypeSymbol type)
        {
            for (INamedTypeSymbol current = type; current != null; current = current.BaseType)
                foreach (AttributeData attribute in current.GetAttributes())
                    if (attribute.AttributeClass?.ToString() == IgnoreAutoRegisterAttributeName)
                        return true;

            return false;
        }
    }
}
