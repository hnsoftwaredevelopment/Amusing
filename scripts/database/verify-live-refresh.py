import http.cookiejar
import os
import time
import urllib.error
import urllib.parse
import urllib.request
from html.parser import HTMLParser


class Tokens(HTMLParser):
    token = None

    def handle_starttag(self, tag, attrs):
        values = dict(attrs)
        if tag == "input" and values.get("name") == "__RequestVerificationToken":
            self.token = values.get("value")


def wait_ready(opener, url):
    deadline = time.monotonic() + 45
    while True:
        try:
            return opener.open(url, timeout=5)
        except urllib.error.URLError as error:
            if isinstance(error, urllib.error.HTTPError) and error.code not in (502, 503, 504):
                raise
            if time.monotonic() >= deadline:
                raise
            time.sleep(2)


def verify(host, login, post, fields, cookies, protected, marker):
    base = f"https://{host}"
    jar = http.cookiejar.CookieJar()
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))

    with wait_ready(opener, base + login) as page:
        tokens = Tokens()
        tokens.feed(page.read().decode())
    if tokens.token:
        fields["__RequestVerificationToken"] = tokens.token

    with opener.open(base + post, urllib.parse.urlencode(fields).encode(), timeout=15):
        pass
    if not any(cookie.name == cookies and cookie.secure for cookie in jar):
        raise RuntimeError(f"No secure login cookie for {host}")
    with opener.open(base + protected, timeout=15) as page:
        if marker not in page.read().decode():
            raise RuntimeError(f"Protected route did not render for {host}")
    print(f"PASS: HTTPS login and protected route on {host}")


def main():
    verify("dev.beheer.amusing-hengelo.nl", "/login", "/signin",
           {"username": os.environ["TEST_ADMIN_USER"], "password": os.environ["TEST_ADMIN_SECRET"]},
           "Amusing.Beheer.Session.v2", "/List-Persons", "Personen")
    verify("dev.mijn.amusing-hengelo.nl", "/account/login", "/account/sign-in",
           {"email": os.environ["TEST_PORTAL_USER"], "password": os.environ["TEST_PORTAL_SECRET"]},
           "Amusing.Mijn.Session", f"/koor/{os.environ['TEST_CHOIR']}", 'class="choir-tabs"')


if __name__ == "__main__":
    main()
