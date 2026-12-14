# Interface review

VRCGT uses a shared WPF theme for the sign-in window, group workspace and dialogs. The interface suite exercises the compiled views with test services and fictional data.

## Render the gallery

From the repository root on Windows, run the following command with the .NET 11 SDK.

```powershell
dotnet run --project tests/UiTests -c Release
```

Open `installer/Output/ui-review/index.html` to browse the gallery. Each thumbnail opens a full-size 144 DPI image. The suite writes view and binding results to `review.json` in the same folder. The 1.2.5 gallery includes 154 images across the workspace, Dashboard, Activity centre, staff reports, avatar review, invitation modes, opener search, background monitoring, incident recovery and dialogs.

## Review a change

| Area | What to check |
| --- | --- |
| Dashboard and Activity centre | Check the chart selector, service states, session history, controls and stop confirmation. Both pages have dedicated compact 125% previews. |
| Navigation | The active group and selected page are easy to identify. The compact workspace keeps actions reachable at 125% scale. |
| Staff & safety | Check the staff summary and timeline together. Switch to the room view, then check role selection, individual search and avatar watchlist controls. |
| Group info | **Member history** stays visible below the banner even with a long group description. The card has its own refresh control, figures, timeline and scan date. |
| Members and join requests | Search, selection, action availability and empty states match the rows on screen. |
| Badge scanner | Results appear during a scan. Unknown and unverified results are distinct. Selection counts include rows hidden by filters. |
| Inviter hub | All five modes open. The SQLite table and column selectors and monitoring controls are reachable in the compact view. |
| Discord and audit logs | Each webhook has a visible label. Event descriptions and symbols identify changes independently of colour. |
| Drafts and dialogs | The account, group, destination, confirmation and cancellation controls are legible and accessible. |

Inspect compact and wide layouts in both themes. Check for clipped text, hidden controls, missing images and low contrast. The suite checks bindings, navigation and control availability. Visual inspection covers spacing and readability.

## Render a sample chart

The optional second argument accepts a local JSON file in the format consumed by [VrcSearchService](../src/Services/VrcSearchService.cs). Use fictional data for documentation. For example, save the following as `installer/Output/example-stats.json` after the first gallery run.

```json
{
  "group_id": "sample",
  "member_count": 2691,
  "online_member_count": 184,
  "post_count": 24,
  "avg_daily_growth_90d": 9.9,
  "last_scanned_at": "2026-08-30T12:00:00Z",
  "member_history": {
    "points": [
      { "ts": 1780272000, "new_member_count": 1800 },
      { "ts": 1782864000, "new_member_count": 2084 },
      { "ts": 1785456000, "new_member_count": 2320 },
      { "ts": 1788048000, "new_member_count": 2691 }
    ]
  }
}
```

```powershell
dotnet run --project tests/UiTests -c Release -- installer/Output/ui-review installer/Output/example-stats.json
```

The extra image, `Public-member-history.png`, shows the native card at its measured height. The [README example](images/member-history.png) uses a denser set of fictional observations. Before publishing screenshots, review every visible name, identifier, address and account field.

## Local code map

For contributors using Graphify, run the extraction from the checkout root. The following commands write the graph next to the checkout and generate the community overview.

```powershell
graphify extract . --code-only --max-workers 2 --no-cluster --out ..
Push-Location ..
graphify cluster-only . --no-label
Pop-Location
```

Review `graphify-out/graph.html` and `graphify-out/GRAPH_REPORT.md` in the parent directory. The graph describes code relationships. Use the test suites to check behaviour.

[Release verification](RELEASE-VERIFICATION.md) · [Windows packaging](UPDATE-RELEASE.md) · [README](../README.md)
