"""The people in scripts/outage-test.sh: runs inside the network without a way out, and uses the installation like browsers do."""
import hashlib
import http.client
import json
import os
import re
import secrets
import socket
import ssl
import sys
import threading
import time
import urllib.request

HOST = 'chat.office.test'
AUTHORITY = '/authority/caddy/pki/authorities/local/root.crt'
STATE = '/tmp/state.json'
LIMIT = 5  # seconds: slower means that something waits for the internet


def check(ok, what):
    if not ok:
        sys.exit(f'FAILED: {what}')


class Person:
    """A browser: trusts the office's certificate authority and keeps cookies."""

    def __init__(self, cookies=None):
        self.cookies = dict(cookies or {})
        self.tls = ssl.create_default_context(cafile=AUTHORITY)

    def call(self, method, path, body=None, headers=None, raw=None, timeout=60):
        headers = {'Origin': f'https://{HOST}', **(headers or {})}
        if self.cookies:
            headers['Cookie'] = '; '.join(f'{k}={v}' for k, v in self.cookies.items())
        data = raw if raw is not None else json.dumps(body).encode() if body is not None else None
        if data is not None:
            headers.setdefault('Content-Type', 'application/json')
        connection = http.client.HTTPSConnection(HOST, timeout=timeout, context=self.tls)
        try:
            connection.request(method, path, data, headers)
            answer = connection.getresponse()
            content = answer.read()
            for name, value in answer.getheaders():
                if name.lower() == 'set-cookie':
                    key, _, rest = value.split(';')[0].partition('=')
                    self.cookies[key] = rest
            return answer.status, content, dict(answer.getheaders())
        finally:
            connection.close()

    def json(self, method, path, body=None, expect=(200, 201, 202, 204), headers=None, raw=None):
        headers = dict(headers or {})
        if method != 'GET' and 'Authorization' not in headers:
            token = json.loads(self.call('GET', '/api/v1/auth/csrf')[1])
            headers[token['headerName']] = token['token']
        status, content, _ = self.call(method, '/api/v1' + path, body, headers, raw)
        check(status in expect, f'{method} {path}: {status} {content[:300]!r}')
        return json.loads(content) if content else None

    def upload(self, conversation, name, content):
        mark = 'x' + secrets.token_hex(8)
        raw = (f'--{mark}\r\nContent-Disposition: form-data; name="file"; filename="{name}"\r\n'
               'Content-Type: text/plain\r\n\r\n').encode() + content + f'\r\n--{mark}--\r\n'.encode()
        return self.json('POST', f'/conversations/{conversation}/attachments', raw=raw,
                         headers={'Content-Type': f'multipart/form-data; boundary={mark}'})['id']


class Live:
    """The live connection of an open window (SignalR, long polling)."""

    def __init__(self, person):
        self.person, self.text, self.open = person, '', True
        status, content, _ = person.call('POST', '/hubs/chat/negotiate?negotiateVersion=1', raw=b'')
        check(status == 200, f'live connection: {status} {content[:200]!r}')
        self.path = '/hubs/chat?id=' + json.loads(content)['connectionToken']
        threading.Thread(target=self.poll, daemon=True).start()
        person.call('POST', self.path, raw=b'{"protocol":"json","version":1}\x1e', headers={'Content-Type': 'text/plain'})
        self.wait('{}\x1e')

    def poll(self):
        while self.open:
            status, content, _ = self.person.call('GET', self.path, timeout=120)
            self.text += content.decode()
            if status != 200:
                return

    def wait(self, text):
        end = time.time() + LIMIT
        while text not in self.text:
            check(time.time() < end, f'live connection: {text!r} did not arrive within {LIMIT} seconds')
            time.sleep(0.02)


def timed(what, action, limit=LIMIT):
    start = time.time()
    result = action()
    took = time.time() - start
    check(took < limit, f'{what}: took {took:.1f} seconds')
    print(f'  {what:<62} {took:5.2f} s')
    return result


def before():
    state = {'password': secrets.token_urlsafe(16), 'people': {}}
    for name in ('Olive', 'Ben'):
        person, email = Person(), f'{name.lower()}@office.test'
        person.json('POST', '/auth/register', {'email': email, 'password': state['password'], 'displayName': name, 'captchaToken': 'none'})
        link = None
        for _ in range(60):
            found = json.load(urllib.request.urlopen(f'http://mailpit:8025/api/v1/search?query=to:{email}'))['messages']
            if found:
                text = json.load(urllib.request.urlopen(f"http://mailpit:8025/api/v1/message/{found[0]['ID']}"))['Text']
                link = re.search(r'user=([0-9a-f-]+)&token=([\w-]+)', text)
                break
            time.sleep(0.5)
        check(link, f'no email for {name}')
        person.json('POST', '/auth/confirm-email', {'userId': link[1], 'token': link[2], 'password': state['password']})
        state['people'][name] = {'email': email, 'id': link[1]}
    olive = Person()
    olive.json('POST', '/auth/login', {'email': 'olive@office.test', 'password': state['password'], 'rememberMe': True})
    company = olive.json('POST', '/organizations', {'name': 'Office'})['id']
    invitation = olive.json('POST', f'/organizations/{company}/invitations', {'email': 'ben@office.test', 'role': 'member'})['id']
    ben = Person()
    ben.json('POST', '/auth/login', {'email': 'ben@office.test', 'password': state['password'], 'rememberMe': True})
    ben.json('POST', f'/organizations/invitations/{invitation}/accept', {})
    group = olive.json('POST', '/conversations/groups', {'title': 'Outage', 'organizationId': company, 'userIds': [state['people']['Ben']['id']]})['id']
    earlier = os.urandom(300_000).hex().encode()
    olive.json('POST', f'/conversations/{group}/messages', {'clientMessageId': 'before', 'body': 'Phone list for emergencies',
                                                          'attachmentIds': [olive.upload(group, 'phones.txt', earlier)]})
    member = state['people']['Ben']['id']
    olive.json('PUT', f'/organizations/{company}/members/{member}/support-agent', {'supportAgent': True})
    widget = olive.json('POST', f'/organizations/{company}/widgets', {'name': 'Shop'})
    widget = widget.get('widget', widget)['id']
    olive.json('PUT', f'/organizations/{company}/widgets/{widget}', {'allowedOrigins': ['https://shop.office.test'], 'responderIds': [member], 'enabled': True})
    state.update(company=company, group=group, widget=widget, earlier=hashlib.sha256(earlier).hexdigest(), cookies=ben.cookies)
    with open(STATE, 'w') as file:
        json.dump(state, file)


def outage():
    with open(STATE) as file:
        state = json.load(file)
    # The network really has no way out, neither by address nor by name.
    for target in (('1.1.1.1', 443), ('8.8.8.8', 53), ('www.example.com', 443)):
        try:
            socket.create_connection(target, 3).close()
        except OSError:
            continue
        sys.exit(f'FAILED: {target[0]} can be reached, so this says nothing about an outage')

    group, password = state['group'], state['password']
    page = timed('Page opens over HTTPS, nothing in it comes from outside', lambda: Person().call('GET', '/'))
    outside = [a for a in re.findall(rb'(?:src|href)="(?:https?:)?//([^/"]+)', page[1]) if a.decode() != HOST]
    check(page[0] == 200 and not outside, f'the page needs {outside}')
    ben = Person(state['cookies'])
    check(timed('Who was signed in stays signed in', lambda: ben.json('GET', '/users/me'))['displayName'] == 'Ben', 'wrong account')
    olive = Person()
    timed('Sign in with a password', lambda: olive.json('POST', '/auth/login', {'email': 'olive@office.test', 'password': password, 'rememberMe': False}))

    # Notifications for a closed browser go through its maker's service: this must not hold up anything.
    olive.json('POST', '/notifications/push/subscriptions', {'endpoint': 'https://fcm.googleapis.com/fcm/send/' + secrets.token_urlsafe(32), 'keys': {
        'p256dh': 'BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM', 'auth': 'tBHItJI5svbpez7KI4CCXg'}})
    live = Live(ben)

    def message(sender, listener, text):
        sent = sender.json('POST', f'/conversations/{group}/messages', {'clientMessageId': text, 'body': text})
        listener.wait(text)
        return sent
    timed('Message, arrives at once in an open window', lambda: message(olive, live, 'The internet is down, we go on here'))
    timed('Answer', lambda: ben.json('POST', f'/conversations/{group}/messages', {'clientMessageId': 'a', 'body': 'Understood'}))
    time.sleep(5)  # The notification for Olive is tried meanwhile.
    timed('Message after a notification that could not leave', lambda: message(olive, live, 'Second message'))

    content = os.urandom(2_000_000).hex().encode()
    file = timed('Upload a file of 4 MB', lambda: olive.upload(group, 'plan.txt', content))
    olive.json('POST', f'/conversations/{group}/messages', {'clientMessageId': 'f', 'body': 'The plan', 'attachmentIds': [file]})
    got = timed('Open it as somebody else', lambda: ben.call('GET', f'/api/v1/attachments/{file}/content'))
    check(got[0] == 200 and got[1] == content, 'the file is not the same')
    items = timed('Read the conversation', lambda: ben.json('GET', f'/conversations/{group}/history'))
    earlier = next(a['id'] for m in (items['items'] if 'items' in items else items['messages']) for a in m.get('attachments') or [] if a['fileName'] == 'phones.txt')
    got = timed('Open a file from before the outage', lambda: ben.call('GET', f'/api/v1/attachments/{earlier}/content'))
    check(hashlib.sha256(got[1]).hexdigest() == state['earlier'], 'the earlier file is not the same')
    found = timed('Search', lambda: ben.json('GET', '/search?q=emergencies'))
    check('Phone list' in json.dumps(found), f'search found nothing: {found}')
    member = state['people']['Ben']['id']
    timed('New group', lambda: olive.json('POST', '/conversations/groups', {'title': 'IT', 'organizationId': state['company'], 'userIds': [member]}))

    visitor = Person()
    session = timed('Website chat opens', lambda: visitor.json('POST', f"/widget/{state['widget']}/sessions", {'parentOrigin': 'https://shop.office.test'},
                                                             headers={'Authorization': 'none', 'Origin': f'https://{HOST}'}))
    bearer = {'Authorization': 'Bearer ' + session['token']}
    timed('Visitor writes', lambda: visitor.json('POST', '/widget/visitor/messages', {'clientMessageId': 'v', 'body': 'Are you open?'}, headers=bearer))
    case = ben.json('GET', f"/organizations/{state['company']}/support/inbox")
    case = re.search(r'"(?:conversationId|id)": "([0-9a-f-]{36})"', json.dumps(case))
    check(case, 'the case is not in the inbox')
    ben.json('POST', f'/support/conversations/{case[1]}/claim', {})
    timed('Support answers', lambda: ben.json('POST', f'/conversations/{case[1]}/messages', {'clientMessageId': 's', 'body': 'Yes, until six'}))
    check('until six' in json.dumps(visitor.json('GET', '/widget/visitor/conversation', headers=bearer)), 'the answer did not reach the visitor')

    # What needs the internet says so soon, instead of hanging.
    nobody = Person()
    refused = timed('New password by email: refused with a reason', lambda: nobody.json(
        'POST', '/auth/forgot-password', {'email': 'ben@office.test', 'captchaToken': 'token'}, expect=(503,)), limit=15)  # Captcha:Turnstile:Timeout is 10 seconds.
    check(refused.get('code') == 'captcha_unavailable' or 'captcha_unavailable' in json.dumps(refused), f'other reason: {refused}')
    ready = Person().call('GET', '/health/ready')
    check(ready[0] == 200, f'the server says it is not ready: {ready[1][:300]!r}')


def silent():
    """Accepts connections on the ports of mail and HTTPS and never answers."""
    kept = []

    def listen(port):
        server = socket.create_server(('', port))
        while True:
            kept.append(server.accept())
    threading.Thread(target=listen, args=(443,)).start()
    listen(1025)


if __name__ == '__main__':
    if sys.argv[1] == 'ready':
        sys.exit(0 if Person().call('GET', '/health/ready', timeout=5)[0] == 200 else 1)
    {'before': before, 'outage': outage, 'silent': silent}[sys.argv[1]]()
