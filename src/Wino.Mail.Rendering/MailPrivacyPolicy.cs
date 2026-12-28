using System.Collections.Generic;
using Wino.Core.Domain;
using Wino.Tuval.Policy;

namespace Wino.Mail.Rendering;

// Personal build: wider tracker and link-cleaning rules for the native reader.
public static class MailPrivacyPolicy
{
    private static readonly string[] ExtraTrackerHosts =
    [
        "trackcmp.net",
        "open.beehiiv.com",
        "t.sailthru.com",
        "click.getresponse.com"
    ];

    private static readonly string[] TrackingPathExtensions = [".gif", ".png", ".jpg", ".jpeg", ".webp", ".php", ".aspx"];

    private static readonly string[] ExtraTrackingPathPrefixes =
    [
        "/pixel",
        "/beacon",
        "/track",
        "/trk",
        "/tracking",
        "/email/open"
    ];

    public static MailPolicy Value { get; } = Create();

    private static MailPolicy Create()
    {
        var baseline = MailPolicy.Default;
        var trackers = baseline.Resources.Trackers;
        var hosts = new List<string>(trackers.Hosts);
        foreach (var host in ExtraTrackerHosts)
        {
            if (!hosts.Contains(host))
                hosts.Add(host);
        }

        var paths = new List<TrackingPathRule>(trackers.Paths);
        foreach (var prefix in ExtraTrackingPathPrefixes)
            paths.Add(new TrackingPathRule(prefix, TrackingPathExtensions));

        var resources = baseline.Resources with { Trackers = trackers with { Hosts = hosts, Paths = paths } };
        var links = baseline.Links with
        {
            TrackingParameters = new List<string>(Constants.LinkTrackingParameters),
            TrackingParameterPrefixes = new List<string> { Constants.LinkTrackingParameterPrefix }
        };

        return baseline with { Resources = resources, Links = links };
    }
}
