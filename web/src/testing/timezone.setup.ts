// Specs compare dates rendered with the local time zone (DatePipe) against literal text, so every run uses UTC
// whatever the machine's zone is. Node honours a TZ set at runtime, before the specs format any date.
declare const process: { env: Record<string, string | undefined> };

process.env['TZ'] = 'UTC';
