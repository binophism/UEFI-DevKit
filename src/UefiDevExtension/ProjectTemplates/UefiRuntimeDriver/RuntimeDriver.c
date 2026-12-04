/** @file
  UEFI Runtime Driver Entry Point Source File.

  Copyright (c) 2026, MohammadMahdi Anbaraki. All rights reserved.
  SPDX-License-Identifier: BSD-2-Clause-Patent
**/

#include <Uefi.h>
#include <Guid/EventGroup.h>
#include <Library/UefiLib.h>
#include <Library/UefiBootServicesTableLib.h>
#include <Library/UefiRuntimeServicesTableLib.h>
#include <Library/UefiRuntimeLib.h>
#include <Library/UefiDriverEntryPoint.h>
#include <Library/DebugLib.h>

STATIC EFI_EVENT  mVirtualAddressChangeEvent = NULL;
STATIC EFI_EVENT  mExitBootServicesEvent     = NULL;
STATIC VOID       *mRuntimeBuffer            = NULL;

VOID
EFIAPI
OnExitBootServices (
  IN EFI_EVENT  Event,
  IN VOID       *Context
  )
{
  DEBUG ((DEBUG_INFO, "[$safeprojectname$] ExitBootServices signaled.\n"));
}

VOID
EFIAPI
OnVirtualAddressChange (
  IN EFI_EVENT  Event,
  IN VOID       *Context
  )
{
  if (mRuntimeBuffer != NULL) {
    EfiConvertPointer (0x0, (VOID **)&mRuntimeBuffer);
  }
}

EFI_STATUS
EFIAPI
$safeprojectname$EntryPoint (
  IN EFI_HANDLE        ImageHandle,
  IN EFI_SYSTEM_TABLE  *SystemTable
  )
{
  EFI_STATUS  Status;

  Status = gBS->CreateEventEx (
                  EVT_NOTIFY_SIGNAL,
                  TPL_NOTIFY,
                  OnExitBootServices,
                  NULL,
                  &gEfiEventExitBootServicesGuid,
                  &mExitBootServicesEvent
                  );
  if (EFI_ERROR (Status)) {
    return Status;
  }

  Status = gBS->CreateEventEx (
                  EVT_NOTIFY_SIGNAL,
                  TPL_NOTIFY,
                  OnVirtualAddressChange,
                  NULL,
                  &gEfiEventVirtualAddressChangeGuid,
                  &mVirtualAddressChangeEvent
                  );
  if (EFI_ERROR (Status)) {
    gBS->CloseEvent (mExitBootServicesEvent);
    return Status;
  }

  DEBUG ((DEBUG_INFO, "[$safeprojectname$] Runtime driver initialized.\n"));
  return EFI_SUCCESS;
}
