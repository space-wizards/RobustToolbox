using System;
using System.Collections.Generic;
using Robust.Shared.Log;
using Xilium.CefGlue;

namespace Robust.Client.WebView.Cef
{
    internal sealed class RobustRequestHandler : CefRequestHandler
    {
        // Anything else (file, chrome, view-source, etc...) is denied.
        private static readonly HashSet<string> AllowedSchemes =
            ["http", "https", "ws", "wss", "data", "blob", "about", "res", "usr"];

        private readonly ISawmill _sawmill;
        private readonly List<Action<IRequestHandlerContext>> _resourceRequestHandlers = new();
        private readonly List<Action<IBeforeBrowseContext>> _beforeBrowseHandlers = new();

        public RobustRequestHandler(ISawmill sawmill)
        {
            _sawmill = sawmill;
        }

        public void AddResourceRequestHandler(Action<IRequestHandlerContext> handler)
        {
            lock (_resourceRequestHandlers)
            {
                _resourceRequestHandlers.Add(handler);
            }
        }

        public void RemoveResourceRequestHandler(Action<IRequestHandlerContext> handler)
        {
            lock (_resourceRequestHandlers)
            {
                _resourceRequestHandlers.Remove(handler);
            }
        }

        public void AddBeforeBrowseHandler(Action<IBeforeBrowseContext> handler)
        {
            lock (_beforeBrowseHandlers)
            {
                _beforeBrowseHandlers.Add(handler);
            }
        }

        public void RemoveBeforeBrowseHandler(Action<IBeforeBrowseContext> handler)
        {
            lock (_beforeBrowseHandlers)
            {
                _beforeBrowseHandlers.Remove(handler);
            }
        }

        protected override CefResourceRequestHandler? GetResourceRequestHandler(
            CefBrowser browser,
            CefFrame frame,
            CefRequest request,
            bool isNavigation,
            bool isDownload,
            string requestInitiator,
            ref bool disableDefaultHandling)
        {
            if (!IsUrlAllowed(request.Url))
            {
                disableDefaultHandling = true;
                return null;
            }

            lock (_resourceRequestHandlers)
            {
                _sawmill.Debug($"HANDLING REQUEST: {request.Url}");

                var context = new CefRequestHandlerContext(isNavigation, isDownload, requestInitiator, request);

                foreach (var handler in _resourceRequestHandlers)
                {
                    handler(context);

                    if (context.IsHandled)
                        disableDefaultHandling = true;

                    if (context.IsCancelled)
                        return null;

                    if (context.Result != null)
                        return new WrapReaderResourceHandler(context.Result.MakeHandler());
                }
            }

            return null;
        }

        private static bool IsUrlAllowed(string url)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var uri) && AllowedSchemes.Contains(uri.Scheme);
        }

        protected override bool OnBeforeBrowse(CefBrowser browser, CefFrame frame, CefRequest request, bool userGesture, bool isRedirect)
        {
            if (!IsUrlAllowed(request.Url))
                return true;

            lock (_beforeBrowseHandlers)
            {
                var context = new CefBeforeBrowseContext(isRedirect, userGesture, request);

                foreach (var handler in _beforeBrowseHandlers)
                {
                    handler(context);

                    if (context.IsCancelled)
                        return true;
                }
            }

            return false;
        }

        private sealed class WrapReaderResourceHandler : CefResourceRequestHandler
        {
            private readonly CefResourceHandler _handler;

            public WrapReaderResourceHandler(CefResourceHandler handler)
            {
                _handler = handler;
            }

            protected override CefCookieAccessFilter? GetCookieAccessFilter(
                CefBrowser browser,
                CefFrame frame,
                CefRequest request)
            {
                return new CookieHandler();
            }

            protected override CefResourceHandler GetResourceHandler(
                CefBrowser browser,
                CefFrame frame,
                CefRequest request)
            {
                return _handler;
            }
        }

        private sealed class CookieHandler : CefCookieAccessFilter
        {
            protected override bool CanSendCookie(CefBrowser browser, CefFrame frame, CefRequest request, CefCookie cookie)
            {
                return true;
            }

            protected override bool CanSaveCookie(CefBrowser browser, CefFrame frame, CefRequest request, CefResponse response, CefCookie cookie)
            {
                return true;
            }
        }
    }
}
