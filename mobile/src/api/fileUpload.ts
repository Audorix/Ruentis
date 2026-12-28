/**
 * One file as a multipart body. Written here because Expo's form sends the file's name in the
 * phone's cache instead of its own, percent-encoded, and the type Android gives it: "audio/mpeg"
 * for .m4a, which the server refuses (Phase 139). The server finds out the type itself.
 */
export class FileUpload {
  readonly boundary: string;

  constructor(
    private readonly name: string,
    private readonly read: () => Promise<Uint8Array>,
  ) {
    this.boundary = `----KnockTwice${Array.from({ length: 24 }, () => Math.floor(Math.random() * 16).toString(16)).join('')}`;
  }

  get contentType(): string {
    return `multipart/form-data; boundary=${this.boundary}`;
  }

  async body(): Promise<Uint8Array<ArrayBuffer>> {
    // RFC 5987: any language, and nothing that could end the header.
    const name = encodeURIComponent(this.name.replace(/[/\\]/g, '_')).replace(/['()*]/g, (c) => `%${c.charCodeAt(0).toString(16).toUpperCase()}`);
    const text = new TextEncoder();
    const before = text.encode(`--${this.boundary}\r\nContent-Disposition: form-data; name="file"; filename*=UTF-8''${name}\r\nContent-Type: application/octet-stream\r\n\r\n`);
    const after = text.encode(`\r\n--${this.boundary}--\r\n`);
    const content = await this.read();
    const body = new Uint8Array(before.length + content.length + after.length);
    body.set(before);
    body.set(content, before.length);
    body.set(after, before.length + content.length);
    return body;
  }
}
