// Generates tests/sl4n.Tests/Masking/syntropylog-default-masking.json, the masking parity spec:
//   node scripts/masking-parity-fixture.cjs <built-SyntropyLog-checkout> <commit> > tests/sl4n.Tests/Masking/syntropylog-default-masking.json
// Runs SyntropyLog's own default masking rules over a list of field names and records, per name,
// which rule category Node applies (first match wins, same order as the engine). It cross-checks
// the rule scan against MaskingEngine.process, so a disagreement fails here, not in the fixture.
const path = require('node:path').resolve(process.argv[2]);
const commit = process.argv[3] ?? 'unknown';
const s = require(path + '/dist/index.cjs');
const rules = s.getDefaultMaskingRules();
const cat = { credit_card: 'card', ssn: 'ssn', email: 'email', phone: 'phone', password: 'redact', token: 'redact' };
const engine = new s.MaskingEngine({});
const keys = [
  // stockflow's report
  'token','Token','Email','RefreshToken','refresh_token','AccessToken','access_token','ClaveTokens','Nickname',
  'ClientSecret','client_secret','Phone','phone','Codigo','Sku','Cliente',
  // credentials, as Node names them
  'password','Password','user_password','pass','pwd','secret','api_key','apiKey','ApiKey','x_api_key','auth_token',
  'jwt','bearer','key','private_key','privateKey','auth','Authorization','credential','credential_id','credentialId',
  'connection_string','ConnectionString','wallet_location','sentinelPassword','session_id','sessionId','SessionId',
  // identifiers
  'email','user_email','EmailAddress','phone_number','PhoneNumber','mobile_number','MobileNumber',
  'credit_card','creditCard','CardNumber','card_number','payment_number','ssn','SSN','social_security','SocialSecurityNumber',
  // sl4n's anchored-only terms (Node does not have them)
  'mail','Mail','mobile','tel','Tel',
  // substring side effects Node accepts
  'Monkey','keyboard','author','Compass','passport','className','hotel','mailbox',
  // must stay in clear
  'id','name','userId','orderId','status','amount','Codigo','Producto','message',
];
const out = [];
for (const k of [...new Set(keys)]) {
  const r = rules.find(r => r.pattern.test(k));
  const c = r ? (r.strategy in cat ? cat[r.strategy] : 'redact') : 'none';
  const v = 'v4lu3-1234567890@x.io';
  const masked = engine.process({ [k]: v })[k];
  if ((c === 'none') !== (masked === v)) throw new Error(`rule/engine disagree on ${k}: ${c} vs ${masked}`);
  if (c === 'redact' && masked !== '[REDACTED]') throw new Error(`redact expected on ${k}: ${masked}`);
  out.push({ key: k, node: c });
}
const version = require(path + '/package.json').version;
const meta = {
  _source: `SyntropyLog ${version} (Syntropysoft/SyntropyLog @ ${commit}), getDefaultMaskingRules() + MaskingEngine.process over each key`,
  _generatedBy: `node scripts/masking-parity-fixture.cjs <path-to-SyntropyLog> ${commit} (${new Date().toISOString().slice(0, 10)})`,
  _categories: 'none = left in clear; email / phone / card / ssn = that identifier rule; redact = the value becomes [REDACTED]',
};
const lines = ['{', ...Object.entries(meta).map(([k, v]) => ` ${JSON.stringify(k)}: ${JSON.stringify(v)},`), ' "cases": ['];
out.forEach((c, i) => lines.push(`  { "key": ${JSON.stringify(c.key)}, "node": ${JSON.stringify(c.node)} }${i < out.length - 1 ? ',' : ''}`));
lines.push(' ]', '}');
console.log(lines.join('\n'));
