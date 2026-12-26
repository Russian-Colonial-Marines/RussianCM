// ReSharper disable ArrangeTrailingCommaInMultilineLists
namespace Content.Server.Entry
{
    public static class IgnoredComponents
    {
        public static string[] List => new[] {
            "ConstructionGhost",
            "IconSmooth",
            "CMUFalseWall", // CMU14: client-only wall smoothing.
            "RuMCNightVisionEffects", // RuMC14: client-only post-processing settings.
            "InteractionOutline",
            "Marker",
            "GuidebookControlsTest",
            "GuideHelp",
            "Clickable",
            "Icon",
            "CableVisualizer",
            "SolutionItemStatus",
            "UIFragment",
            "PdaBorderColor",
            "InventorySlots",
            "LightFade",
            "HolidayRsiSwap",
            "OptionsVisualizer",
            "AnomalyScannerScreen",
            "MultipartMachineGhost",
            "DirectionalArrowIndicator",
            "IconSmoothRandom",
            "RotationDrawDepth",
        };
    }
}
