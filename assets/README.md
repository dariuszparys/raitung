# Raitung artwork

The mole keeps the books by headlamp. In miners’ language, a *Raitung* was the account of a mine’s housekeeping.

| Use | SVG source | PNG export |
| --- | --- | --- |
| README logo with light and dark modes | [Raitung](raitung.svg) | |
| NuGet package icon | [Mole](raitung-icon.svg) | [128 × 128, transparent](raitung-icon.png) |
| GitHub social preview | [Banner](raitung-banner.svg) | [1280 × 640](raitung-banner.png) |
| README link to the film | | [Still with play button, 960 × 540](raitung-film.jpg) |

The still comes from the [Raitung film](https://www.youtube.com/watch?v=iXd2rqN41JE) and shows an invented invoice.

Each SVG stands alone. The `mole` and `wordmark` groups share the same drawing across files.
When editing a group, carry its contents across and keep each file’s placement transform.
The lettering is outlined. The two supporting lines use Lato Regular from the invoice renderer.

To reproduce the PNGs from the repository root with resvg 0.47.0, run

```sh
resvg --skip-system-fonts -w 128 assets/raitung-icon.svg assets/raitung-icon.png
resvg --skip-system-fonts assets/raitung-banner.svg assets/raitung-banner.png
```

`just pack` embeds the icon and checks it in every package. GitHub’s social preview uses a separate
[upload in repository settings](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/customizing-your-repositorys-social-media-preview).
