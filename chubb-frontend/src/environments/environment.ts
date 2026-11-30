/** Dev: relative URLs; `ng serve` proxies /api → Claims API (5080) and /api/v1/analytics → Analytics (5090). See proxy.conf.json. */
export const environment = {
  production: false,
  apiBaseUrl: '',
  analyticsBaseUrl: '',
  /** How often an open claim page re-fetches, so status changes made by the other party appear. */
  claimRefreshMs: 30_000,
};
