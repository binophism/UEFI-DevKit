/** @file
  EDK II Library Implementation File.

  Copyright (c) 2026, MohammadMahdi Anbaraki. All rights reserved.
  SPDX-License-Identifier: BSD-2-Clause-Patent
**/

#include <Base.h>
#include <Library/BaseLib.h>
#include <Library/DebugLib.h>
#include "$safeprojectname$.h"

RETURN_STATUS
EFIAPI
$safeprojectname$Initialize (
  VOID
  )
{
  DEBUG ((DEBUG_INFO, "[$safeprojectname$] Library initialized.\n"));
  return RETURN_SUCCESS;
}
