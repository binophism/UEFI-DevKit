using System;
using System.Collections.Generic;

namespace UefiDevExtension.Editor
{
    public static class Edk2CatalogDocs
    {
        private static readonly Dictionary<string, (string Title, string Description)> SectionDocs =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Defines"] = ("EDK II [Defines] Section", "Required module, package, or platform metadata (BASE_NAME, FILE_GUID, MODULE_TYPE, PLATFORM_NAME, OUTPUT_DIRECTORY)."),
                ["Sources"] = ("EDK II [Sources] Section", "Lists source files (.c, .h, .nasm, .vfr, .uni, .asl) compiled by this module. Supports architecture modifiers like [Sources.X64]."),
                ["Packages"] = ("EDK II [Packages] Section", "Lists package declaration (.dec) files whose public headers, GUIDs, protocols, and PCDs are consumed by this module."),
                ["LibraryClasses"] = ("EDK II [LibraryClasses] Section", "In INF: required library classes. In DSC: maps library class names to concrete .inf implementations."),
                ["Protocols"] = ("EDK II [Protocols] Section", "Lists UEFI protocol GUIDs produced, consumed, or located by this module or declared by this package."),
                ["Guids"] = ("EDK II [Guids] Section", "Lists EFI_GUID names used for configuration tables, HOBs, variable namespaces, or event groups."),
                ["Ppis"] = ("EDK II [Ppis] Section", "Lists PEI-phase PEIM-to-PEIM Interface (PPI) GUIDs used or declared."),
                ["Depex"] = ("EDK II [Depex] Section", "Dependency expression (AND / OR / NOT / BEFORE / AFTER / TRUE) controlling when DXE/PEI dispatchers load this driver."),
                ["BuildOptions"] = ("EDK II [BuildOptions] Section", "Toolchain-specific compiler/linker flags (e.g. MSFT:*_*_*_CC_FLAGS, GCC:*_*_*_CC_FLAGS)."),
                ["Components"] = ("EDK II [Components] Section", "Lists all .inf module components built as part of this platform DSC, with optional per-module <LibraryClasses> or <Pcds*> overrides."),
                ["SkuIds"] = ("EDK II [SkuIds] Section", "Defines SKU ID numeric identifiers and names supported by the platform DSC."),
                ["Includes"] = ("EDK II [Includes] Section", "Declares public C header include directories exported by this .dec package."),
                ["PcdsFeatureFlag"] = ("EDK II [PcdsFeatureFlag] Section", "Boolean compile-time feature flag PCDs (FeaturePcdGet)."),
                ["PcdsFixedAtBuild"] = ("EDK II [PcdsFixedAtBuild] Section", "Immutable build-time constant PCDs (FixedPcdGet*)."),
                ["PcdsPatchableInModule"] = ("EDK II [PcdsPatchableInModule] Section", "Binary-patchable PCDs embedded in the module image (PatchPcdGet*)."),
                ["PcdsDynamic"] = ("EDK II [PcdsDynamic] Section", "Runtime-modifiable PCDs stored in the PCD database."),
                ["PcdsDynamicDefault"] = ("EDK II [PcdsDynamicDefault] Section", "Dynamic PCDs initialized with default values in DSC."),
                ["PcdsDynamicHii"] = ("EDK II [PcdsDynamicHii] Section", "Dynamic PCDs backed by UEFI HII non-volatile variables."),
                ["PcdsDynamicEx"] = ("EDK II [PcdsDynamicEx] Section", "Dynamic PCDs identified externally by token space GUID + token number across binary modules."),
                ["FD"] = ("EDK II [FD] Flash Device", "Defines layout, base address, size, and Firmware Volume (FV) regions of a flash image (.fd)."),
                ["FV"] = ("EDK II [FV] Firmware Volume", "Defines files, drivers, applications, and aprioris packed into a firmware volume."),
                ["Rule"] = ("EDK II [Rule] Section", "Defines FDF GenFds encapsulation rules mapping INF module outputs into FFS sections.")
            };

        private static readonly Dictionary<string, (string Title, string Description)> KeywordDocs =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["INF_VERSION"] = ("INF_VERSION", "EDK II INF specification version (for example 0x00010005 or 1.29)."),
                ["BASE_NAME"] = ("BASE_NAME", "C-identifier name of the module; determines the output .efi / .lib filename."),
                ["FILE_GUID"] = ("FILE_GUID", "Unique GUID identifying this FFS file / module in firmware volumes (must be globally unique)."),
                ["MODULE_TYPE"] = ("MODULE_TYPE", "EDK II execution phase/type: UEFI_APPLICATION, DXE_DRIVER, DXE_RUNTIME_DRIVER, DXE_SMM_DRIVER, PEIM, SEC, BASE, MM_STANDALONE."),
                ["ENTRY_POINT"] = ("ENTRY_POINT", "C function called when the image or driver starts (e.g. UefiMain or DriverEntry)."),
                ["UNLOAD_IMAGE"] = ("UNLOAD_IMAGE", "Optional C function called when a UEFI driver or application is unloaded via gBS->UnloadImage()."),
                ["LIBRARY_CLASS"] = ("LIBRARY_CLASS", "Declares the library class name implemented by this .inf (optionally restricted to specific MODULE_TYPEs with '|')."),
                ["CONSTRUCTOR"] = ("CONSTRUCTOR", "Library initialization function automatically called by AutoGen before the module entry point."),
                ["DESTRUCTOR"] = ("DESTRUCTOR", "Library teardown function automatically called by AutoGen when the module exits/unloads."),
                ["OUTPUT_DIRECTORY"] = ("OUTPUT_DIRECTORY", "Root directory under WORKSPACE where build.exe places intermediate objects, AutoGen files, and final .efi / .fd binaries."),
                ["FLASH_DEFINITION"] = ("FLASH_DEFINITION", "Path to the .fdf Flash Description File used by GenFds to assemble firmware images."),
                ["SUPPORTED_ARCHITECTURES"] = ("SUPPORTED_ARCHITECTURES", "Pipe-separated architectures supported by this DSC (e.g. X64|IA32|AARCH64)."),
                ["BUILD_TARGETS"] = ("BUILD_TARGETS", "Pipe-separated build configurations supported (DEBUG|RELEASE|NOOPT)."),
                ["UEFI_APPLICATION"] = ("MODULE_TYPE: UEFI_APPLICATION", "Application launched from UEFI Shell or Boot Manager; freed from memory upon return from UefiMain."),
                ["DXE_DRIVER"] = ("MODULE_TYPE: DXE_DRIVER", "Boot-service driver dispatched during DXE phase; stays resident until ExitBootServices."),
                ["DXE_RUNTIME_DRIVER"] = ("MODULE_TYPE: DXE_RUNTIME_DRIVER", "Driver that remains resident after ExitBootServices and can serve OS runtime calls."),
                ["DXE_SMM_DRIVER"] = ("MODULE_TYPE: DXE_SMM_DRIVER", "System Management Mode driver executing in SMRAM."),
                ["PEIM"] = ("MODULE_TYPE: PEIM", "Pre-EFI Initialization Module executing early in CAR/temporary RAM before DRAM DXE."),
                ["MM_STANDALONE"] = ("MODULE_TYPE: MM_STANDALONE", "Standalone Management Mode driver independent of DXE boot services.")
            };

        public static bool TryGetSectionDoc(string rawHeader, out string title, out string description)
        {
            title = string.Empty;
            description = string.Empty;
            if (string.IsNullOrWhiteSpace(rawHeader))
                return false;

            string inner = rawHeader.Trim().Trim('[', ']');
            string baseSection = inner.Split('.')[0].Trim();
            if (SectionDocs.TryGetValue(baseSection, out var doc))
            {
                title = doc.Title;
                description = doc.Description;
                return true;
            }

            return false;
        }

        public static bool TryGetKeywordDoc(string word, out string title, out string description)
        {
            title = string.Empty;
            description = string.Empty;
            if (string.IsNullOrWhiteSpace(word))
                return false;

            if (KeywordDocs.TryGetValue(word.Trim(), out var doc))
            {
                title = doc.Title;
                description = doc.Description;
                return true;
            }

            return false;
        }
    }
}
