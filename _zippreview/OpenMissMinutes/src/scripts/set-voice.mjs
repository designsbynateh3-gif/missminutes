// Configure the OpenClaw gateway text-to-speech voice used by Miss Minutes.
// Usage: node set-voice.mjs <google-api-key> [model] [voice]
// The key is written only to your local OpenClaw config. It is not stored in this repo.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const apiKey = process.argv[2] || process.env.GOOGLE_API_KEY;
if (!apiKey) {
  console.error('Usage: node set-voice.mjs <google-api-key> [model] [voice]');
  process.exit(2);
}
const model = process.argv[3] || 'gemini-3.8-flash-lite-tts';
const voice = process.argv[4] || 'Kore';

const appData = path.join(os.homedir(), 'AppData', 'Roaming', 'OpenClawTray');
const gw = JSON.parse(fs.readFileSync(path.join(appData, 'gateways.json'), 'utf8')).gateways[0];
const TOKEN = gw.sharedGatewayToken;
const url = gw.url && /^ws/.test(gw.url) ? gw.url : 'ws://127.0.0.1:18789';

const ttsBlock = {
  auto: 'always',
  provider: 'google',
  providers: {
    google: {
      apiKey,
      model,
      speakerVoice: voice,
      audioProfile:
        'Speak in a warm, friendly Texas country woman accent with a gentle southern drawl. Sound cheerful, cozy, and a little sassy, like a small-town Texas gal.'
    }
  }
};

const ws = new WebSocket(url);
let nextId = 1;
const pending = new Map();
function send(method, params = {}) {
  const id = String(nextId++);
  ws.send(JSON.stringify({ type: 'req', id, method, params }));
  return new Promise((resolve) => pending.set(id, resolve));
}

ws.addEventListener('message', async (ev) => {
  const m = JSON.parse(typeof ev.data === 'string' ? ev.data : ev.data.toString());
  if (m.type === 'res' && pending.has(m.id)) {
    const r = pending.get(m.id);
    pending.delete(m.id);
    r(m);
    return;
  }
  if (m.type === 'event' && m.event === 'connect.challenge') {
    const c = await send('connect', {
      minProtocol: 4, maxProtocol: 4,
      client: { id: 'gateway-client', version: '1.2.3', platform: 'win32', mode: 'backend' },
      role: 'operator', scopes: ['operator.read', 'operator.write', 'operator.admin'],
      caps: [], commands: [], permissions: {},
      auth: { token: TOKEN }, locale: 'en-US', userAgent: 'openmissminutes/1.0'
    });
    if (!c.ok) { console.error('Connect failed. Is OpenClaw running?', JSON.stringify(c.error || c)); process.exit(1); }
    const cur = await send('config.get', {});
    const hash = cur.payload && (cur.payload.hash ?? cur.payload.baseHash ?? cur.payload.configHash);
    const out = await send('config.patch', { raw: JSON.stringify({ tts: ttsBlock }), baseHash: hash });
    if (!out.ok) { console.error('Save failed:', JSON.stringify(out.error || out)); process.exit(1); }
    const st = await send('tts.status', {});
    console.log('Voice saved. TTS status:', JSON.stringify(st.payload));
    const test = await send('tts.speak', { text: "Hey sugar, it's Miss Minutes. Time to get a move on, alright?" });
    console.log(test.ok ? 'Test speech: OK' : 'Test speech failed: ' + JSON.stringify(test.error).slice(0, 300));
    ws.close();
    process.exit(0);
  }
});
setTimeout(() => { console.error('Timed out talking to the OpenClaw gateway.'); process.exit(2); }, 90000);
