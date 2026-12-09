using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

// 只在类型已经违规时才取语义模型定位报错行，编译期即报错，无需顾虑分析器性能
#pragma warning disable RS1030

namespace EasyFramework
{
    /// <summary>
    /// UI 面板传参接口约束：一个 IUiView 实现只能实现一种 IUiEnable / IUiDisable 变体。
    /// <para>接口可以任意叠加，C# 无法在语言层面阻止，这里用编译期诊断兜住。</para>
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public class EFUiArgsAnalyzer : DiagnosticAnalyzer
    {
        // 按全名匹配而不引用 EF.UI 程序集：分析器运行在编译器进程里，不能依赖业务程序集
        private const string UiNamespace = "EasyFramework.Ui";
        private const string UiViewName = "IUiView";
        private const string UiEnableName = "IUiEnable";
        private const string UiDisableName = "IUiDisable";

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
            ImmutableArray.Create(UiRules.MultipleUiEnableVariants, UiRules.MultipleUiDisableVariants);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();

            context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
        }

        private static void AnalyzeType(SymbolAnalysisContext context)
        {
            var type = (INamedTypeSymbol)context.Symbol;
            if (type.TypeKind != TypeKind.Class && type.TypeKind != TypeKind.Struct)
                return;

            var enableVariants = new List<INamedTypeSymbol>();
            var disableVariants = new List<INamedTypeSymbol>();
            bool isView = false;

            foreach (var iface in type.AllInterfaces)
            {
                if (iface.ContainingNamespace?.ToString() != UiNamespace)
                    continue;

                switch (iface.Name)
                {
                    case UiViewName:
                        isView = true;
                        break;
                    case UiEnableName:
                        enableVariants.Add(iface);
                        break;
                    case UiDisableName:
                        disableVariants.Add(iface);
                        break;
                }
            }

            if (!isView)
                return;

            if (enableVariants.Count > 1)
                context.ReportDiagnostic(Diagnostic.Create(
                    UiRules.MultipleUiEnableVariants,
                    FindBaseListLocation(context, type, enableVariants),
                    type.Name,
                    Describe(enableVariants)));

            if (disableVariants.Count > 1)
                context.ReportDiagnostic(Diagnostic.Create(
                    UiRules.MultipleUiDisableVariants,
                    FindBaseListLocation(context, type, disableVariants),
                    type.Name,
                    Describe(disableVariants)));
        }

        private static string Describe(List<INamedTypeSymbol> variants)
            => string.Join(", ", variants.Select(v => v.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));

        /// <summary>
        /// 定位到声明了这些接口的基类列表条目，报错才落在违规的那一行（分部类要跨文件找）。
        /// 全部来自继承而不在本类型基类列表里时，退回到类型声明位置。
        /// </summary>
        private static Location FindBaseListLocation(SymbolAnalysisContext context, INamedTypeSymbol type,
            List<INamedTypeSymbol> variants)
        {
            var variantNames = new HashSet<string>(variants.Select(v => v.ToString()));
            Location location = null;

            foreach (var syntaxRef in type.DeclaringSyntaxReferences)
            {
                if (syntaxRef.GetSyntax(context.CancellationToken) is not TypeDeclarationSyntax declaration ||
                    declaration.BaseList == null)
                    continue;

                SemanticModel model = context.Compilation.GetSemanticModel(declaration.SyntaxTree);
                foreach (var baseType in declaration.BaseList.Types)
                {
                    ITypeSymbol symbol = model.GetTypeInfo(baseType.Type, context.CancellationToken).Type;
                    if (symbol != null && variantNames.Contains(symbol.ToString()))
                        location = baseType.GetLocation();
                }
            }

            return location ?? type.Locations.FirstOrDefault() ?? Location.None;
        }
    }
}