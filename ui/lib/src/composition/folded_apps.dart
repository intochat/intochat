const Set<String> foldedApps = {'usage', 'friends', 'vault'};

bool isFoldedApp(String app) => foldedApps.contains(app.trim().toLowerCase());
