// Made-up data for the screenshots of the settings and status pages (no real TVs or people)
const now = new Date().toISOString();
module.exports = {
  'Stingray/Updates': { AppLatest: '0.16.7', ServerLatest: '0.21.4', ServerInstalled: '0.21.4', ServerBehind: false, ReleaseUrl: 'https://github.com/sudoicezen/stingray/releases', CheckedAt: now,
    DropFolder: '/config/plugins/configurations/Stingray/app', NewestApp: '0.16.7', PasswordSaved: true, ServerTime: '03:12', ScanSuggestions: ['192.168.1.0/24'],
    Rokus: [
      { Ip: '192.168.1.60', Name: 'Living Room', Reachable: true, DeveloperMode: true, Version: '0.16.7', Behind: false, Added: false, Auto: '2026-12-24 03:05: 0.16.7 Installed.' },
      { Ip: '192.168.1.61', Name: 'Bedroom', Reachable: true, DeveloperMode: true, Version: '0.16.5', Behind: true, Added: false },
      { Ip: '192.168.1.62', Name: 'Kitchen TV', Reachable: true, DeveloperMode: true, Version: null, Behind: true, Added: true }] },
  'Stingray/Rokus/ScanAll': { Running: true, Started: true, Plan: ['192.168.1.0/24', '192.168.0.0/16'], Ranges: ['192.168.1.0/24', '192.168.0.0/16'], Done: 27648, Total: 65788,
    Found: [{ Ip: '192.168.1.60', Name: 'Living Room', DeveloperMode: true, Known: true }, { Ip: '192.168.1.61', Name: 'Bedroom', DeveloperMode: true, Known: true },
            { Ip: '192.168.1.62', Name: 'Kitchen TV', DeveloperMode: true, Known: true }, { Ip: '192.168.4.20', Name: 'Garage', DeveloperMode: false, Known: false }] },
  'Stingray/Rokus': [{ Ip: '192.168.1.60', Name: 'Living Room', Reachable: true, Ticked: true, Last: 'opened Stingray 2 minutes ago' }, { Ip: '192.168.1.61', Name: 'Bedroom', Reachable: true, Ticked: true, Last: null }, { Ip: '192.168.1.62', Name: 'Kitchen TV', Reachable: true, Ticked: false, Last: null }],
  'Stingray/Dashboard': { Time: now,
    Tvs: [
      { DeviceName: 'Living Room', Client: 'Stingray', ApplicationVersion: '0.16.7', UserName: 'Alex', Playing: 'Summit Sports', Paused: false, Position: null, Transcoding: false, IdleMinutes: 0 },
      { DeviceName: 'Bedroom', Client: 'Stingray', ApplicationVersion: '0.16.5', UserName: 'Sam', Playing: 'Orbit Kitchen: Moon Cheese', Paused: true, Position: '0:01:07', Transcoding: false, IdleMinutes: 2 },
      { DeviceName: 'Kitchen TV', Client: 'Stingray', ApplicationVersion: '0.16.7', UserName: 'Alex', Playing: null, Paused: false, Position: null, Transcoding: false, IdleMinutes: 5 },
      { DeviceName: 'Phone', Client: 'Jellyfin Android', ApplicationVersion: '2.6.3', UserName: 'Sam', Playing: 'Sintel', Paused: false, Position: '0:04:44', Transcoding: true, IdleMinutes: 0 }],
    Channels: [
      { Name: 'Summit Sports', OpenMinutes: 42, Watchers: ['Alex on Living Room'], Multiviews: 1, IsRecording: true, RecordingMinutes: 40, ClosesInSeconds: null },
      { Name: 'Summit Sports 2', OpenMinutes: 38, Watchers: [], Multiviews: 1, IsRecording: false, RecordingMinutes: 0, ClosesInSeconds: null },
      { Name: 'Harbor News 24', OpenMinutes: 12, Watchers: [], Multiviews: 0, IsRecording: false, RecordingMinutes: 0, ClosesInSeconds: 168 }],
    Streams: { Connected: true, Limit: 4, InUse: 3 },
    Requests: { Connected: true, Total: 2, Waiting: [{ Title: 'Cosmos Laundromat', Year: 2015, Who: 'Sam', Type: 'Film', Added: now }, { Title: 'Paper Moons', Year: 2022, Who: 'Alex', Type: 'Show (season 2)', Added: now }] } }
};
