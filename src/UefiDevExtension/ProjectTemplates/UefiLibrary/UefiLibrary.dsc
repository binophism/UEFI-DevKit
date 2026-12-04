## @file
#  Platform Description file for building standalone EDK II Library.
#
#  Copyright (c) 2026, MohammadMahdi Anbaraki. All rights reserved.
#  SPDX-License-Identifier: BSD-2-Clause-Patent
##

[Defines]
  PLATFORM_NAME                  = $safeprojectname$
  PLATFORM_GUID                  = $guid3$
  PLATFORM_VERSION               = 0.1
  DSC_SPECIFICATION              = 0x00010005
  OUTPUT_DIRECTORY               = Build/$safeprojectname$
  SUPPORTED_ARCHITECTURES        = X64|IA32
  BUILD_TARGETS                  = DEBUG|RELEASE|NOOPT
  SKUID_IDENTIFIER               = DEFAULT

[LibraryClasses]
  BaseLib|MdePkg/Library/BaseLib/BaseLib.inf
  DebugLib|MdePkg/Library/BaseDebugLibNull/BaseDebugLibNull.inf
  RegisterFilterLib|MdePkg/Library/RegisterFilterLibNull/RegisterFilterLibNull.inf

[BuildOptions]
  MSFT:*_*_*_CC_FLAGS = /Zc:wchar_t-

[Components]
  $safeprojectname$.inf
