class ApiConfig {
  const ApiConfig({
    this.seedBaseUrl = '',
  });

  final String seedBaseUrl;

  static ApiConfig fromEnvironment() {
    const rawValue = String.fromEnvironment('LIVE_RECORDER_API_BASE_URL');
    return ApiConfig(seedBaseUrl: rawValue.trim());
  }

  bool get hasSeedBaseUrl => seedBaseUrl.isNotEmpty;
}
