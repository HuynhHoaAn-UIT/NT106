"""Run only against the local demo with Mailpit. Uses disposable users."""
import json
import re
import uuid
import socket
import struct
from urllib.request import Request, urlopen
from urllib.error import HTTPError

inbox = "http://127.0.0.1:8025/api/v1/"
email = f"{uuid.uuid4().hex}@example.test"
registration = dict(email=email, fullName="An Nguyen", password="Original123!")
identity = dict(email=email)


def call(path, data=None, expected=200, token=None, method=None):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    body = json.dumps(data).encode() if data is not None else None
    req = Request("http://127.0.0.1:5116/api/" + path, body, headers, method=method)
    try:
        response = urlopen(req, timeout=10)
    except HTTPError as error:
        response = error
    with response:
        raw = response.read()
        assert response.status == expected, (path, response.status, raw[:180])
        if response.headers.get_content_type() == "application/json":
            return json.loads(raw)


def latest_code():
    messages = json.load(urlopen(inbox + "messages"))["messages"]
    msg = next(m for m in messages if m["To"][0]["Address"] == email)
    body = json.load(urlopen(inbox + "message/" + msg["ID"]))["Text"]
    return re.search(r"\b[0-9]{6}\b", body).group()


def frame(stream, kind, body):
    packet = json.dumps(dict(header=dict(version=1, type=kind, requestId="test"), body=body)).encode()
    stream.write(struct.pack(">I", len(packet)) + packet)
    stream.flush()
    length, = struct.unpack(">I", stream.read(4))
    return json.loads(stream.read(length))["header"]["type"]


def connect():
    return socket.create_connection(("127.0.0.1", 8085), timeout=10).makefile("rwb")


call("auth/register", registration)
call("auth/register", registration, 400)
old = call("auth/login", registration)
token = old["token"]
other = dict(registration, email="peer-" + email)
call("auth/register", other)
peer_user = call("auth/login", other)
peer = peer_user["token"]
a, b = connect(), connect()
assert frame(a, "AUTH", dict(token=token)) == "AUTH_RESULT"
assert frame(b, "AUTH", dict(token=peer)) == "AUTH_RESULT"
call("auth/restore/request", identity, 404)
call("auth/forgot-password", identity)
old_code = latest_code()
call("user/account", token=token, method="DELETE")
assert frame(b, "PRIVATE_MESSAGE", dict(receiverId=old["userId"], text="test")) == "ERROR"
assert frame(a, "PRIVATE_MESSAGE", dict(receiverId=peer_user["userId"], text="test")) == "ERROR"
call("user/profile", token=token, expected=401)
call("auth/login", registration, 401)
call("auth/forgot-password", identity, 404)
call("auth/register", dict(registration, email=" " + email.upper() + " ", fullName="Other"), 409)
assert old["userId"] not in [u["userId"] for u in call("user/list", token=peer)]
confirm = dict(identity, otp=old_code, newPassword="Restored123!")
call("auth/restore/confirm", confirm, 400)
call("auth/restore/request", identity)
call("auth/restore/request", identity, 429)
confirm["otp"] = latest_code()
call("auth/restore/confirm", dict(confirm, otp="000000"), 400)
call("auth/reset-password", confirm, 400)
call("auth/verify-otp", confirm)
call("auth/login", registration, 401)
call("auth/restore/confirm", confirm)
call("auth/restore/confirm", confirm, 400)
call("auth/login", registration, 401)
call("user/profile", token=token, expected=401)
current = call("auth/login", dict(identity, password=confirm["newPassword"]))
assert current["userId"] == old["userId"] and current["fullName"] == old["fullName"]
assert old["userId"] in [u["userId"] for u in call("user/list", token=peer)]
call("user/profile", token=current["token"])
assert frame(a, "AUTH", dict(token=token)) == "ERROR"
assert frame(a, "AUTH", dict(token=current["token"])) == "AUTH_RESULT"
assert frame(a, "PRIVATE_MESSAGE", dict(receiverId=peer_user["userId"], text="test")) == "PRIVATE_MESSAGE"
a.close()
b.close()
call("auth/forgot-password", identity)
reset = dict(identity, otp=latest_code(), newPassword="Password456!")
call("auth/reset-password", reset)
call("auth/reset-password", reset, 400)
call("user/profile", token=current["token"], expected=401)
call("auth/login", dict(identity, password=reset["newPassword"]))
print("PASS account restoration, OTP isolation, token revocation, directory, password reset")
