using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UefiDevExtension.Commands;
using UefiDevExtension.Services;

namespace UefiDevExtension.Tests
{
    [TestClass]
    public class GuidHelperTests
    {
        [TestMethod]
        public void TryParseGuid_RoundTripsCStructAndRegistryFormats()
        {
            var original = new Guid("12345678-9abc-def0-1122-334455667788");

            string cStruct = GuidHelper.FormatCStruct(original);
            Assert.AreEqual("{ 0x12345678, 0x9abc, 0xdef0, { 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88 } }", cStruct);

            Assert.IsTrue(GuidHelper.TryParseGuid(cStruct, out Guid parsedFromStruct));
            Assert.AreEqual(original, parsedFromStruct);

            Assert.IsTrue(GuidHelper.TryParseGuid(GuidHelper.FormatRegistry(original), out Guid parsedFromUuid));
            Assert.AreEqual(original, parsedFromUuid);

            Assert.IsTrue(GuidHelper.TryParseGuid("{" + original.ToString("D").ToUpperInvariant() + "}", out Guid parsedFromBraced));
            Assert.AreEqual(original, parsedFromBraced);
        }

        [TestMethod]
        public void TryParseGuid_RejectsInvalidInput()
        {
            Assert.IsFalse(GuidHelper.TryParseGuid(null, out _));
            Assert.IsFalse(GuidHelper.TryParseGuid("", out _));
            Assert.IsFalse(GuidHelper.TryParseGuid("{ 0x1234, 0x56 }", out _));
            Assert.IsFalse(GuidHelper.TryParseGuid("not-a-guid", out _));
        }

        [TestMethod]
        public void Formatters_GenerateValidEdk2Identifiers()
        {
            var g = new Guid("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

            string dec = GuidHelper.FormatDecDeclaration("MyCustomProtocol", g);
            Assert.IsTrue(dec.StartsWith("gMyCustomProtocolGuid = { 0xaaaaaaaa", StringComparison.Ordinal));

            string cGlobal = GuidHelper.FormatCGlobalDefinition("gMyCustomProtocolGuid", g);
            Assert.IsTrue(cGlobal.StartsWith("GLOBAL_REMOVE_IF_UNREFERENCED EFI_GUID gMyCustomProtocolGuid = ", StringComparison.Ordinal));

            string header = GuidHelper.FormatCHeader("MyCustomProtocol", g);
            Assert.IsTrue(header.Contains("#define MY_CUSTOM_PROTOCOL_GUID"));
            Assert.IsTrue(header.Contains("extern EFI_GUID gMyCustomProtocolGuid;"));
        }

        [TestMethod]
        public void FormatContextAwareGuid_MatchesFileType()
        {
            var g = new Guid("01234567-89ab-cdef-0123-456789abcdef");

            Assert.AreEqual(g.ToString("D"), GuidGeneratorCommand.FormatContextAwareGuid("App.inf", "FILE_GUID = ", g));
            Assert.AreEqual(g.ToString("D"), GuidGeneratorCommand.FormatContextAwareGuid("Pkg.dec", "PACKAGE_GUID = ", g));
            Assert.AreEqual(GuidHelper.FormatCStruct(g), GuidGeneratorCommand.FormatContextAwareGuid("Pkg.dec", "gMyGuid = ", g));
            Assert.AreEqual(GuidHelper.FormatCStruct(g), GuidGeneratorCommand.FormatContextAwareGuid("Main.c", "EFI_GUID g = ", g));
        }
    }
}
