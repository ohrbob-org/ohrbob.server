using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ohrbob.Web.Controllers;

/// <summary>
/// Reference page for the shared pivot-tab component. It is deliberately not
/// linked from the app navigation; open <c>/PivotDemo</c> to see the component
/// on its own.
/// </summary>
[AllowAnonymous]
public class PivotDemoController : Controller
{
    public IActionResult Index() => View();
}
