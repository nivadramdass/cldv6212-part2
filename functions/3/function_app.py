import json
import time
import base64
import urllib.request, urllib.error, urllib.parse
import xml.etree.ElementTree as ET
import azure.functions as func

# ---- HARD-CODED SAS CONNECTION (yours) ----
CONN = (
    "BlobEndpoint=https://st10457025cldv6212.blob.core.windows.net/;"
    "QueueEndpoint=https://st10457025cldv6212.queue.core.windows.net/;"
    "FileEndpoint=https://st10457025cldv6212.file.core.windows.net/;"
    "TableEndpoint=https://st10457025cldv6212.table.core.windows.net/;"
    "SharedAccessSignature=sv=2024-11-04&ss=bfqt&srt=sco&sp=rwdlacupiytfx&se=2025-12-25T21:02:20Z&st=2025-10-06T12:47:20Z&spr=https&sig=p%2FrSqh5XWkFGJIcw6sGjg1%2BxTxlmLrmcDEYXnRNYmU8%3D"
)

def _get(conn: str, key: str) -> str:
    for seg in conn.split(";"):
        if seg.startswith(key + "="):
            return seg.split("=", 1)[1]
    return ""

QUEUE_ENDPOINT = _get(CONN, "QueueEndpoint").rstrip("/")
SAS = _get(CONN, "SharedAccessSignature")  # starts with sv=...

def _date_hdr():
    return time.strftime("%a, %d %b %Y %H:%M:%S GMT", time.gmtime())

def _headers(extra=None, xml=False):
    h = {
        "x-ms-version": "2020-10-02",
        "x-ms-date": _date_hdr(),
        "Accept": "application/xml",
    }
    if xml:
        h["Content-Type"] = "application/xml"
    if extra:
        h.update(extra)
    return h

def _request(url, method="GET", data: bytes | None = None, headers=None):
    req = urllib.request.Request(url, data=data, headers=headers or {})
    if method not in ("GET", "POST"):
        req.get_method = lambda: method
    with urllib.request.urlopen(req, timeout=60) as resp:
        return resp.getcode(), resp.read()

def _ensure_queue(qname: str):
    # Create queue if not exists:
    # PUT https://<acct>.queue.core.windows.net/<qname>?{sas}
    url = f"{QUEUE_ENDPOINT}/{urllib.parse.quote(qname, safe='')}?{SAS}"
    try:
        _request(url, method="PUT", data=b"", headers=_headers())
    except urllib.error.HTTPError as e:
        if e.code != 204 and e.code != 201 and e.code != 409:
            # 201/204 = created, 409 = exists
            raise

def _enqueue(qname: str, text: str, visibility_timeout=0, ttl=7*24*3600):
    # Azure Queue expects Base64 content inside XML
    b64 = base64.b64encode(text.encode("utf-8")).decode("ascii")
    body = f"<QueueMessage><MessageText>{b64}</MessageText></QueueMessage>".encode("utf-8")
    url = f"{QUEUE_ENDPOINT}/{urllib.parse.quote(qname, safe='')}/messages?{SAS}"
    if visibility_timeout:
        url += f"&visibilitytimeout={int(visibility_timeout)}"
    if ttl:
        url += f"&messagettl={int(ttl)}"
    _request(url, method="POST", data=body, headers=_headers(xml=True))

def _peek(qname: str, n=5):
    url = f"{QUEUE_ENDPOINT}/{urllib.parse.quote(qname, safe='')}/messages?peekonly=true&numofmessages={int(n)}&{SAS}"
    _, raw = _request(url, headers=_headers())
    # Parse XML
    root = ET.fromstring(raw or b"<QueueMessagesList/>")
    out = []
    for msg in root.findall("QueueMessage"):
        txt = msg.findtext("MessageText") or ""
        # Try decode (if not base64, leave raw)
        try:
            decoded = base64.b64decode(txt).decode("utf-8")
        except Exception:
            decoded = txt
        out.append({
            "messageText": decoded,
            "raw": txt,
            "insertionTime": msg.findtext("InsertionTime"),
            "expirationTime": msg.findtext("ExpirationTime"),
        })
    return out

def _dequeue_one(qname: str, visibility_timeout=60):
    # Get one message (makes it invisible for visibility_timeout)
    get_url = f"{QUEUE_ENDPOINT}/{urllib.parse.quote(qname, safe='')}/messages?numofmessages=1&visibilitytimeout={int(visibility_timeout)}&{SAS}"
    _, raw = _request(get_url, headers=_headers())
    root = ET.fromstring(raw or b"<QueueMessagesList/>")
    msg = root.find("QueueMessage")
    if msg is None:
        return None
    msg_id = msg.findtext("MessageId")
    pop = msg.findtext("PopReceipt")
    txt = msg.findtext("MessageText") or ""
    try:
        decoded = base64.b64decode(txt).decode("utf-8")
    except Exception:
        decoded = txt

    # Delete it
    del_url = f"{QUEUE_ENDPOINT}/{urllib.parse.quote(qname, safe='')}/messages/{msg_id}?popreceipt={urllib.parse.quote(pop, safe='')}&{SAS}"
    _request(del_url, method="DELETE", headers=_headers())

    return {"messageText": decoded, "raw": txt, "messageId": msg_id}

app = func.FunctionApp(http_auth_level=func.AuthLevel.FUNCTION)

@app.function_name(name="QueueRWHttp")
@app.route(route="QueueRWHttp", methods=[func.HttpMethod.POST])
def queue_rw_http(req: func.HttpRequest) -> func.HttpResponse:
    try:
        body = req.get_json()
    except ValueError:
        return func.HttpResponse("Body must be JSON.", status_code=400)

    action = (body.get("action") or "enqueue").lower()  # enqueue|peek|dequeue
    qname  = body.get("queue", "transactions")
    msg    = body.get("message", "{}")

    try:
        _ensure_queue(qname)

        if action == "enqueue":
            _enqueue(qname, msg)
            return func.HttpResponse(json.dumps({"ok": True, "action": "enqueue", "queue": qname}),
                                     mimetype="application/json", status_code=200)

        if action == "peek":
            items = _peek(qname, n=int(body.get("max", 5)))
            return func.HttpResponse(json.dumps({"ok": True, "action": "peek", "queue": qname, "messages": items}),
                                     mimetype="application/json", status_code=200)

        if action == "dequeue":
            m = _dequeue_one(qname)
            if not m:
                return func.HttpResponse(json.dumps({"ok": True, "action": "dequeue", "empty": True}),
                                         mimetype="application/json", status_code=200)
            return func.HttpResponse(json.dumps({"ok": True, "action": "dequeue", "message": m}),
                                     mimetype="application/json", status_code=200)

        return func.HttpResponse("Invalid action. Use enqueue|peek|dequeue.", status_code=400)

    except Exception as e:
        return func.HttpResponse(f"Error: {e}", status_code=500)
