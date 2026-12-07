/// Apps folded into another app's surface (mirrors `AppVisibilityPolicy.FoldedApps`
/// on the server): `apps.installed` leaves them out of the launcher, yet they
/// still open by id, as Settings > Billing & Usage opens `usage` and Chat opens
/// `friends`.
const Set<String> foldedApps = {'usage', 'friends', 'vault'};

bool isFoldedApp(String app) => foldedApps.contains(app.trim().toLowerCase());
