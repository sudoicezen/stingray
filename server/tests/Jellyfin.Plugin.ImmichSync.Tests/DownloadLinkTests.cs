using System.Linq;
using System.Reflection;
using Jellyfin.Plugin.ImmichSync.Api;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

/// <summary>Download apps (Downloader on a TV) ask with HEAD before they fetch: the install links must answer it.</summary>
public class DownloadLinkTests
{
    [Theory]
    [InlineData(nameof(GetStingrayController.AndroidPackage))]
    [InlineData(nameof(GetStingrayController.AndroidShort))]
    [InlineData(nameof(GetStingrayController.Package))]
    public void InstallLinksAnswerHead(string action)
    {
        var method = typeof(GetStingrayController).GetMethod(action, BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(method);
        Assert.True(method!.GetCustomAttributes<HttpHeadAttribute>().Any());
        Assert.True(method.GetCustomAttributes<HttpGetAttribute>().Any());
    }
}
