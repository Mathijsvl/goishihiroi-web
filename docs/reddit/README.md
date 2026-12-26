# Reddit images

For the subreddit (Mod tools → Community appearance).

| File | Use | Size |
|---|---|---|
| `avatar-256.png` | Community avatar (Reddit shows it as a circle) | 256 × 256 |
| `avatar-512.png` | The same, sharper, if Reddit accepts it | 512 × 512 |
| `banner-1920x384.png` | Banner (desktop) | 1920 × 384 |

The `.html` files are the sources. To make the PNGs again after a change, with Chrome:

```powershell
$chrome = "C:\Program Files\Google\Chrome\Application\chrome.exe"
& $chrome --headless=new --hide-scrollbars --window-size=256,256 --screenshot="$PWD\avatar-256.png" "file:///$PWD/avatar.html"
& $chrome --headless=new --hide-scrollbars --force-device-scale-factor=2 --window-size=256,256 --screenshot="$PWD\avatar-512.png" "file:///$PWD/avatar.html"
& $chrome --headless=new --hide-scrollbars --window-size=1920,384 --screenshot="$PWD\banner-1920x384.png" "file:///$PWD/banner.html"
```
