"""Browser check, run after e2e.py: settings page and stock web slideshow."""
import sys
from playwright.sync_api import sync_playwright
out = sys.argv[1]
with sync_playwright() as p:
    page = p.chromium.launch().new_page(viewport={"width": 1280, "height": 720}, locale="en-US")  # without a locale jellyfin-web throws
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e) + " @ " + (e.stack or "")[:300]))
    page.goto("http://proxy/web/"); page.wait_for_timeout(5000)
    if page.locator("#txtManualName").count() == 0 or not page.locator("#txtManualName").is_visible():
        page.locator(".btnManual, .cardContent").first.click(); page.wait_for_timeout(1000)
    if page.locator("#txtManualName").is_visible(): page.fill("#txtManualName", "admin")
    page.fill("#txtManualPassword", "test-only"); page.keyboard.press("Enter"); page.wait_for_timeout(5000)
    page.screenshot(path=f"{out}/1-home.png")
    page.goto("http://proxy/web/#/configurationpage?name=Immich%20Sync"); page.wait_for_timeout(5000)
    page.screenshot(path=f"{out}/2-config.png", full_page=True)
    status = lambda: page.locator("#ImmichLinkStatus").inner_text()
    print("folder:", page.locator("#ImmichFolder").text_content(), "| status:", repr(status()))
    links = page.input_value("#ImmichLinks")
    page.fill("#ImmichLinks", links + "\nhttp://photos.test/albums/01890a5d-ac96-774b-bcce-b302099a8057\n")
    page.click("#ImmichSyncForm button[type=submit]"); page.wait_for_timeout(4000)
    print("with a private album address:", repr(status())); page.screenshot(path=f"{out}/2b-config-error.png", full_page=True)
    page.fill("#ImmichLinks", links); page.click("#ImmichSyncForm button[type=submit]"); page.wait_for_timeout(4000)
    page.reload(); page.wait_for_timeout(6000)
    print("links kept after save and reload:", page.input_value("#ImmichLinks") == links, repr(status()))
    page.on("response", lambda r: r.status >= 400 and print("HTTP", r.status, r.url[:160]))
    page.goto("http://proxy/web/#/home"); page.wait_for_timeout(5000)
    page.locator("a:visible", has_text="Immich").first.click(); page.wait_for_timeout(6000)
    page.screenshot(path=f"{out}/3-library.png"); print("library url:", page.url)
    page.locator("a:visible, button:visible", has_text="Trip_").first.click(); page.wait_for_timeout(6000)
    page.screenshot(path=f"{out}/3-album.png"); print("album url:", page.url, "| cards:", page.locator(".card:visible").count())
    page.locator(".btnPlay:visible, .btnPlayAll:visible, button[title='Play']:visible, button[title='Play All']:visible").first.click(); page.wait_for_timeout(4000)
    img = page.locator(".slideshowDialog img, .slideshowSwiperContainer img")
    print("slides:", img.count(), "| loaded widths:", img.evaluate_all("els => els.map(e => e.naturalWidth)"))
    page.screenshot(path=f"{out}/4-slideshow.png")
    print("page errors:", errors)
