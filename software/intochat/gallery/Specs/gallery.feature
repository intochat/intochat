Feature: Multi-Mount Reactive Media Gallery (intochat/gallery)

  Scenario: Indexes media across local, Cloud, and Google Drive mounts and launches matching ArtCraft studio
    Given "storage://local/photos/hero.psd" and "storage://gdrive/scenes/bot.glb" exist
    When MediaGallery scans mounts and filters by "3D & CAD"
    Then "bot.glb" is listed with 1-click studio launch intent for "artcraft/solidcraft"
    When "storage.item.changed" fires for a new "storage://cloud/clips/demo.mp4"
    Then Gallery reactively includes "demo.mp4" under "Video & Audio"

  Scenario: Smart Gallery performs natural-language search and opens GalleryLightbox with OCR tags
    Given "storage://local/photos/hero.psd" and "storage://gdrive/scenes/bot.glb" exist
    When the owner opens "app.gallery", searches "mascot", and opens the lightbox
    Then "modal:gallery-lightbox" displays OCR metadata and records smart search telemetry
