/** @file
  ACPI Source Language (ASL) definition for $safeitemname$.

  SPDX-License-Identifier: BSD-2-Clause-Patent
**/

DefinitionBlock ("$safeitemname$.aml", "DSDT", 2, "UEFI  ", "DEVKIT  ", 0x00000001)
{
  Scope (\_SB)
  {
    Device (DEV0)
    {
      Name (_HID, "PNP0A08")
      Name (_UID, Zero)

      Method (_STA, 0, NotSerialized)
      {
        Return (0x0F)
      }
    }
  }
}
