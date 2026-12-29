using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Robust.Client.UserInterface
{
    /// <summary>
    ///     Helper for opening <see cref="Uri"/>s on the user's machine.
    /// </summary>
    [NotContentImplementable]
    public interface IUriOpener
    {
        /// <summary>
        ///     Open a <see cref="Uri" /> in the user's web browser.
        /// </summary>
        /// <remarks>
        ///     The URI must be an absolute <c>http://</c> or <c>https://</c> URI.
        /// </remarks>
        /// <param name="uri">The uri to open.</param>
        /// <exception cref="ArgumentException">
        ///     Thrown if the URI is not absolute or for HTTP or HTTPS.
        /// </exception>
        void OpenUri(Uri uri);

        /// <summary>
        ///     Open a URI in the user's web browser.
        /// </summary>
        /// <remarks>
        ///     The URI must be an absolute <c>http://</c> or <c>https://</c> URI.
        /// </remarks>
        /// <param name="uriString">The uri to open.</param>
        /// <exception cref="ArgumentException">
        ///     Thrown if the URI is not absolute or for HTTP or HTTPS.
        /// </exception>
        void OpenUri(string uriString);
    }

    internal abstract class UriOpenerBase : IUriOpener
    {
        public void OpenUri(Uri uri)
        {
            if (!uri.IsAbsoluteUri)
            {
                throw new ArgumentException("URI must be absolute.");
            }

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                throw new ArgumentException("URI must be for HTTP or HTTPS.");
            }

            // Never use virtual members (ToString()) of the passed instance!! content may have overridden them.
            // Copy the string too: AbsoluteUri can return the instance content passed in, and it's used on another thread.
            var safeUri = new Uri(new string(uri.AbsoluteUri.AsSpan()), UriKind.Absolute);
            if (safeUri.Scheme != Uri.UriSchemeHttp && safeUri.Scheme != Uri.UriSchemeHttps)
            {
                throw new ArgumentException("URI must be for HTTP or HTTPS.");
            }

            var url = safeUri.AbsoluteUri;
            Task.Run(() => DoOpen(url));
        }

        public void OpenUri(string uriString)
        {
            if (!Uri.IsWellFormedUriString(uriString, UriKind.Absolute))
            {
                throw new ArgumentException("URI must be well formed & absolute.");
            }

            var uri = new Uri(uriString, UriKind.Absolute);
            OpenUri(uri);
        }

        protected abstract void DoOpen(string url);
    }

    internal sealed class UriOpener : UriOpenerBase
    {
        protected override void DoOpen(string url)
        {
            Process.Start(new ProcessStartInfo(url) {UseShellExecute = true});
        }
    }

    internal sealed class UriOpenerDummy : UriOpenerBase
    {
        protected override void DoOpen(string url)
        {
            // Literally nothing.
        }
    }
}
