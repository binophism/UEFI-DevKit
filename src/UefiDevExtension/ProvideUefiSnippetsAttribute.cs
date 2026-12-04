using System;
using Microsoft.VisualStudio.Shell;

namespace UefiDevExtension
{
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
    internal sealed class ProvideUefiSnippetsAttribute : RegistrationAttribute
    {
        private readonly string _language;
        private readonly string _displayName;
        private readonly string _relativePath;

        public ProvideUefiSnippetsAttribute(string language, string displayName, string relativePath)
        {
            _language = language;
            _displayName = displayName;
            _relativePath = relativePath;
        }

        public override void Register(RegistrationContext context)
        {
            using Key key = context.CreateKey($@"Languages\CodeExpansions\{_language}\Paths");
            key.SetValue(_displayName, $@"$PackageFolder$\{_relativePath.Trim('\\', '/')}\");
        }

        public override void Unregister(RegistrationContext context)
        {
            context.RemoveKey($@"Languages\CodeExpansions\{_language}\Paths");
        }
    }
}
