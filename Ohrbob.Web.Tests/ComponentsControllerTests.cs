using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Ohrbob.Web.Controllers;

namespace Ohrbob.Web.Tests;

public class ComponentsControllerTests
{
    private static ComponentsController Create(bool enabled)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ComponentsControllerEnabled"] = enabled ? "true" : null
            })
            .Build();
        return new ComponentsController(configuration);
    }

    [Test]
    public void Disabled_EveryComponentPageReturnsNotFound()
    {
        var controller = Create(false);

        Assert.That(controller.Index(), Is.TypeOf<Microsoft.AspNetCore.Mvc.NotFoundResult>());
        Assert.That(controller.Panorama(), Is.TypeOf<Microsoft.AspNetCore.Mvc.NotFoundResult>());
        Assert.That(controller.StationCard(), Is.TypeOf<Microsoft.AspNetCore.Mvc.NotFoundResult>());
        Assert.That(controller.PlaylistEntry(), Is.TypeOf<Microsoft.AspNetCore.Mvc.NotFoundResult>());
        Assert.That(controller.StationFeed(), Is.TypeOf<Microsoft.AspNetCore.Mvc.NotFoundResult>());
        Assert.That(controller.DiscoverFeed(), Is.TypeOf<Microsoft.AspNetCore.Mvc.NotFoundResult>());
    }

    [Test]
    public void Enabled_EveryComponentPageReturnsAView()
    {
        var controller = Create(true);

        Assert.That(controller.Index(), Is.TypeOf<Microsoft.AspNetCore.Mvc.ViewResult>());
        Assert.That(controller.Panorama(), Is.TypeOf<Microsoft.AspNetCore.Mvc.ViewResult>());
        Assert.That(controller.StationCard(), Is.TypeOf<Microsoft.AspNetCore.Mvc.ViewResult>());
        Assert.That(controller.PlaylistEntry(), Is.TypeOf<Microsoft.AspNetCore.Mvc.ViewResult>());
        Assert.That(controller.StationFeed(), Is.TypeOf<Microsoft.AspNetCore.Mvc.ViewResult>());
        Assert.That(controller.DiscoverFeed(), Is.TypeOf<Microsoft.AspNetCore.Mvc.ViewResult>());
    }
}
