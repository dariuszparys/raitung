# Raitung artwork

The mole keeps the books by headlamp. In miners’ language, a *Raitung* was the account of a mine’s housekeeping.

| Use | SVG source | PNG export |
| --- | --- | --- |
| README logo with light and dark modes | [Raitung](raitung.svg) | |
| NuGet package icon | [Mole](raitung-icon.svg) | [128 × 128, transparent](raitung-icon.png) |
| GitHub social preview | [Banner](raitung-banner.svg) | [1280 × 640](raitung-banner.png) |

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

## The name

*Raitung* is an old German word for rendering accounts. Anyone who managed someone else's
money had to present a regular statement of income and expenses
([Deutsches Rechtswörterbuch: Reitung](https://www.rzuser.uni-heidelberg.de/~cd2/drw/e/re/itun/reitung.htm)).
It comes from the verb *raiten*, "to calculate, to render an account, to pay". In miners'
language it meant rendering the account of a mine's housekeeping
([Grimm, Deutsches Wörterbuch: rait](https://www.dwds.de/wb/dwb/rait)). The word survives in
Austrian administrative history ([Wien Geschichte Wiki: Rait…](https://www.geschichtewiki.wien.gv.at/Rait%E2%80%A6)).

The origin of *raiten* is disputed. Grimm relates it to Old High German *reiti*, "ready".
Counting might originally have meant setting out the price of a purchase. The Wien
Geschichte Wiki derives it from the Latin *ratiocinor*, "to calculate".

An invoice is a small *Raitung*, an account of what is owed.
