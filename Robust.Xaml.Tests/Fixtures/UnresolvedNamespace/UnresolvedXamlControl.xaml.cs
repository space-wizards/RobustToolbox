using Robust.Client.UserInterface;
using Robust.Client.UserInterface.XAML;

namespace Robust.Xaml.Tests.Fixtures.UnresolvedNamespace;

public partial class UnresolvedXamlControl : Control
{
    public UnresolvedXamlControl()
    {
        RobustXamlLoader.Load(this);
    }
}