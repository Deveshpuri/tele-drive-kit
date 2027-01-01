'use strict';
// Shares drive folders (each one is a private channel) with one connected person, as a view-only member.
// Loaded by Tele2Drive (see Setup.cs). The Share window only drops request files and reads share-status.json;
// everything that talks to Telegram is here.
//  - Only the drive's own folder channels are ever touched, never other groups or the app's storage channel.
//  - A new folder stays private until the user says yes.
//  - People are added slowly, and everything stops as soon as Telegram complains.
const fs = require('fs');
const path = require('path');

const MIN = 60 * 1000, DAY = 24 * 60 * MIN;
const GAP_MIN = 4 * MIN, GAP_MAX = 7 * MIN; // between two adds
const PER_DAY = 8;                          // adds in any 24 hours
const LINK_DAYS = 7;

// These answers mean "this person can't be added this way", not "slow down"
const NEEDS_LINK = /USER_PRIVACY_RESTRICTED|USER_NOT_MUTUAL_CONTACT|USER_CHANNELS_TOO_MUCH|USER_KICKED|USER_BLOCKED|MISSING_INVITEE/;
const COMPLAINT = /FLOOD|TOO_MANY|SPAM|USER_RESTRICTED|A wait of/i;

const text = (e) => String((e && (e.errorMessage || e.message)) || e);

class Share {
  constructor({ engine, Api, bigInt, dir, log, now = Date.now, random = Math.random }) {
    Object.assign(this, { engine, Api, bigInt, dir, now, random });
    this.log = (m) => (log || (() => {}))('Share: ' + m);
    this.file = path.join(dir, 'share.json');
    this.inbox = path.join(dir, 'share-requests');
    this.busy = false;
    this.lastStatus = '';
    this.found = null;   // looked up, not connected yet
    this.notice = '';
    this.data = { user: null, askNew: true, paused: '', nextAdd: 0, adds: [], folders: {} };
    this.broken = false;
    if (fs.existsSync(this.file)) {
      try { Object.assign(this.data, JSON.parse(fs.readFileSync(this.file, 'utf8'))); }
      catch (e) { this.broken = true; this.log('share.json could not be read, sharing is off: ' + text(e)); }
    }
  }

  save() {
    const tmp = this.file + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify(this.data));
    fs.renameSync(tmp, this.file);
  }

  get tg() { const e = this.engine(); return e && e.tg && e.tg.client && e.index ? e.tg : null; }

  /** The drive's own folder channels: [{id, name, ref}] */
  channels() {
    const pastas = this.engine().index.meta.pastas || {};
    return Object.values(pastas)
      .filter((x) => x && !x.off && x.ref && x.ref.type === 'channel')
      .map((x) => ({ id: String(x.ref.id), name: String(x.path).replace(/^\//, ''), ref: x.ref }));
  }

  input(ref) { return new this.Api.InputChannel({ channelId: this.bigInt(ref.id), accessHash: this.bigInt(ref.hash || 0) }); }
  peer(ref) { return new this.Api.InputPeerChannel({ channelId: this.bigInt(ref.id), accessHash: this.bigInt(ref.hash || 0) }); }
  person() { return new this.Api.InputUser({ userId: this.bigInt(this.data.user.id), accessHash: this.bigInt(this.data.user.hash) }); }
  personPeer() { return new this.Api.InputPeerUser({ userId: this.bigInt(this.data.user.id), accessHash: this.bigInt(this.data.user.hash) }); }
  call(request) { return this.tg.client.invoke(request); }

  // ---------- requests from the Share window ----------
  async command(r) {
    const d = this.data;
    if (r.cmd === 'find') {
      this.found = null;
      const typed = String(r.username || '').trim();
      const digits = typed.replace(/[\s().-]/g, '');
      const phone = /^\+[1-9]\d{7,14}$/.test(digits) ? digits.slice(1) : '';
      if (!phone && /^\+?\d+$/.test(digits)) { this.notice = 'Type the full number with + and the country code, like +44 7700 900123.'; return; }
      const name = typed.replace(/^(https?:\/\/)?t\.me\//i, '').replace(/^@/, '');
      if (!phone && !/^[A-Za-z][A-Za-z0-9_]{3,31}$/.test(name)) { this.notice = 'That is not a Telegram username or phone number.'; return; }
      try {
        // the number is only looked up; nobody is saved to the contacts
        const res = await this.call(phone ? new this.Api.contacts.ResolvePhone({ phone }) : new this.Api.contacts.ResolveUsername({ username: name }));
        const u = (res.users || [])[0];
        if (!u || !(res.peer instanceof this.Api.PeerUser)) this.notice = 'That is not a person.';
        else if (u.self) this.notice = 'That is your own account.';
        else if (u.bot || u.deleted) this.notice = 'That is a bot or a deleted account.';
        else {
          this.notice = '';
          this.found = { id: String(u.id), hash: String(u.accessHash), username: phone ? (u.username ? '@' + u.username : 'number ending ' + phone.slice(-4)) : '@' + name, name: [u.firstName, u.lastName].filter(Boolean).join(' ') || 'No name', contact: !!u.mutualContact };
        }
      } catch (e) { this.notice = /PHONE/.test(text(e)) ? 'Nobody found with that number. They may not use Telegram, or their privacy settings hide it. Ask for their @username.' : /USERNAME/.test(text(e)) ? 'Nobody has the username @' + name + '.' : 'Could not look it up: ' + text(e); }
    } else if (r.cmd === 'connect') {
      if (!this.found || this.found.id !== String(r.id)) { this.notice = 'Look the person up again.'; return; }
      if (d.user && d.user.id !== this.found.id && Object.values(d.folders).some((f) => f.member || f.link)) {
        this.notice = 'Remove ' + d.user.name + ' first.';
        return;
      }
      d.user = this.found;
      this.found = null;
      d.folders = {};
      // folders that exist now wait for the ticks in the window; only later ones get a popup
      for (const c of this.channels()) d.folders[c.id] = { state: 'private' };
      this.log('connected ' + d.user.username);
    } else if (r.cmd === 'set' && d.user) {
      const known = new Set(this.channels().map((c) => c.id));
      for (const [id, share] of Object.entries(r.folders || {})) if (known.has(id)) this.choose(id, share === true);
    } else if (r.cmd === 'ask') d.askNew = r.value !== false;
    else if (r.cmd === 'resume') { d.paused = ''; d.nextAdd = Math.max(d.nextAdd, this.now() + MIN); }
    else if (r.cmd === 'disconnect' && d.user) {
      d.leaving = true;
      for (const id of Object.keys(d.folders)) this.choose(id, false);
    }
  }

  choose(id, share) {
    const f = this.data.folders[id] || (this.data.folders[id] = { state: 'private' });
    if (share && this.data.leaving) return;
    if (share) { if (f.state !== 'added' && f.state !== 'link') { f.state = 'waiting'; f.why = ''; } }
    else f.state = f.member || f.link ? 'removing' : 'private';
  }

  async takeRequests() {
    if (!fs.existsSync(this.inbox)) return;
    for (const name of fs.readdirSync(this.inbox).filter((n) => n.endsWith('.req')).sort()) {
      const file = path.join(this.inbox, name);
      let r = null;
      try { r = JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '')); } catch (e) { this.log('bad request: ' + text(e)); }
      fs.unlinkSync(file); // before acting: a request must never run twice
      if (r) await this.command(r);
      this.save();
    }
  }

  // ---------- Telegram ----------
  pause(why) {
    this.data.paused = why;
    this.log('stopped, Telegram said: ' + why);
  }

  async isMember(c) {
    try { await this.call(new this.Api.channels.GetParticipant({ channel: this.input(c.ref), participant: this.personPeer() })); return true; }
    catch (e) { if (/USER_NOT_PARTICIPANT|PARTICIPANT_ID_INVALID/.test(text(e))) return false; throw e; }
  }

  async makeLink(c, f) {
    const r = await this.call(new this.Api.messages.ExportChatInvite({
      peer: this.peer(c.ref), usageLimit: 1, expireDate: Math.floor(this.now() / 1000) + LINK_DAYS * 86400, title: 'Tele2Drive share',
    }));
    f.link = r.link;
    f.state = 'link';
    this.log('"' + c.name + '": cannot be added directly, made an invite link');
  }

  async add(c, f) {
    try {
      if (!(await this.isMember(c))) {
        this.data.adds.push(this.now());
        this.data.nextAdd = this.now() + GAP_MIN + Math.floor(this.random() * (GAP_MAX - GAP_MIN));
        this.save(); // counted even if the app closes during the call
        await this.call(new this.Api.channels.InviteToChannel({ channel: this.input(c.ref), users: [this.person()] }));
        // Telegram can answer "ok" without adding someone whose privacy settings block it
        if (!(await this.isMember(c))) throw new Error('MISSING_INVITEE');
      }
      f.state = 'added'; f.member = true; f.why = '';
      this.log('"' + c.name + '": added');
    } catch (e) {
      const m = text(e);
      if (COMPLAINT.test(m)) return this.pause(m);
      if (!NEEDS_LINK.test(m)) { f.state = 'failed'; f.why = m; this.log('"' + c.name + '": ' + m); return; }
      f.why = 'Their privacy settings block adding.';
      try { await this.makeLink(c, f); }
      catch (x) { if (COMPLAINT.test(text(x))) return this.pause(text(x)); f.state = 'failed'; f.why = text(x); }
    }
  }

  async remove(c, f) {
    try {
      if (f.link) {
        try { await this.call(new this.Api.messages.EditExportedChatInvite({ peer: this.peer(c.ref), link: f.link, revoked: true })); }
        catch (e) { if (!/INVITE_HASH_EXPIRED|INVITE_REVOKED|INVITE_HASH_INVALID/.test(text(e))) throw e; }
      }
      if (await this.isMember(c)) {
        const rights = (blocked) => new this.Api.ChatBannedRights({ untilDate: 0, viewMessages: blocked });
        await this.call(new this.Api.channels.EditBanned({ channel: this.input(c.ref), participant: this.personPeer(), bannedRights: rights(true) }));
        // lift the block again, so the same person can be added back later
        await this.call(new this.Api.channels.EditBanned({ channel: this.input(c.ref), participant: this.personPeer(), bannedRights: rights(false) }));
        if (await this.isMember(c)) throw new Error('still a member');
      }
      this.data.folders[c.id] = { state: 'private' };
      this.log('"' + c.name + '": removed');
    } catch (e) {
      f.why = 'Not removed yet: ' + text(e);
      f.retry = this.now() + (COMPLAINT.test(text(e)) ? 15 : 2) * MIN; // removing is never given up
      this.log('"' + c.name + '": ' + f.why);
    }
  }

  /** One small step; called every few seconds. */
  async step() {
    if (this.busy || this.broken || !this.tg) return;
    this.busy = true;
    try {
      const before = JSON.stringify(this.data);
      await this.takeRequests();
      const d = this.data, now = this.now(), all = this.channels();
      if (d.user) {
        const byId = new Map(all.map((c) => [c.id, c]));
        for (const id of Object.keys(d.folders)) if (!byId.has(id) && !d.folders[id].member && !d.folders[id].link) delete d.folders[id];
        if (!d.leaving) for (const c of all) if (!d.folders[c.id]) d.folders[c.id] = { state: d.askNew ? 'ask' : 'waiting' };
        const pick = (state) => all.find((c) => d.folders[c.id] && d.folders[c.id].state === state && !(d.folders[c.id].retry > now));

        d.adds = d.adds.filter((t) => now - t < DAY);
        const gone = pick('removing');
        if (gone) await this.remove(gone, d.folders[gone.id]);
        else if (d.leaving && !all.some((c) => d.folders[c.id] && d.folders[c.id].state === 'removing')) {
          this.log('disconnected ' + d.user.username);
          d.user = null; d.leaving = false; d.folders = {};
        } else if (!d.paused && !d.leaving && now >= d.nextAdd && d.adds.length < PER_DAY) {
          const next = pick('waiting');
          if (next) await this.add(next, d.folders[next.id]);
        }
      }
      if (JSON.stringify(this.data) !== before) this.save();
    } catch (e) { this.log(text(e)); }
    finally { this.busy = false; this.writeStatus(); }
  }

  writeStatus() {
    if (!this.tg) return;
    const d = this.data;
    const waiting = Object.values(d.folders).some((f) => f.state === 'waiting');
    const full = d.adds.length >= PER_DAY;
    const s = JSON.stringify({
      user: d.user && { name: d.user.name, username: d.user.username },
      found: this.found && { id: this.found.id, name: this.found.name, username: this.found.username, contact: this.found.contact },
      notice: this.broken ? 'share.json is damaged; sharing is off.' : this.notice,
      askNew: d.askNew, leaving: !!d.leaving, paused: d.paused,
      nextAdd: waiting && !d.paused ? (full ? Math.max(d.nextAdd, d.adds[0] + DAY) : d.nextAdd) : 0,
      folders: this.channels().sort((a, b) => a.name.localeCompare(b.name)).map((c) => {
        const f = d.folders[c.id] || { state: 'private' };
        return { id: c.id, name: c.name, state: f.state, why: f.why || '', link: f.link || '' };
      }),
    });
    if (s === this.lastStatus) return;
    try { fs.writeFileSync(path.join(this.dir, 'share-status.json'), s); this.lastStatus = s; } catch {}
  }
}

module.exports = { Share };
