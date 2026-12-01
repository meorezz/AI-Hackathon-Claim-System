/** Prod: served behind one gateway/ingress that routes the same paths, so URLs stay relative. */
export const environment = {
  production: true,
  apiBaseUrl: '',
  analyticsBaseUrl: '',
  claimRefreshMs: 30_000,
};
