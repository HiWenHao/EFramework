namespace EasyFramework
{
    /// <summary>
    /// 所有的诊断ID
    /// </summary>
    public record DiagnosticIds
    {
        #region Core [ 0，100 )

        // 测试函数使用报错
        public const string UseGetTypeInsteadId = "EF0001";

        // 依赖自身
        public const string SelfDependencyId = "EF0002";

        // 循环依赖
        public const string CyclicDependencyId = "EF0003";

        // IgnoreAutoRegister 类型不能同时是单例和管理器
        public const string IgnoreAutoRegisterManagerConflictId = "EF0004";

        #endregion

        #region UI [ 100, 200 )

        // UI 面板实现了多种 IUiEnable 传参类型
        public const string MultipleUiEnableVariantsId = "EF0100";

        // UI 面板实现了多种 IUiDisable 传参类型
        public const string MultipleUiDisableVariantsId = "EF0101";

        #endregion
    }
}