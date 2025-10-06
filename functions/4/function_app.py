import json
import time
import base64
import urllib.request, urllib.error, urllib.parse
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

FILE_ENDPOINT = _get(CONN, "FileEndpoint").rstrip("/")
SAS = _get(CONN, "SharedAccessSignature")

def _rfc1123():
    return time.strftime("%a, %d %b %Y %H:%M:%S GMT", time.gmtime())

def _headers(extra=None):
    h = {
        "x-ms-version": "2021-12-02",
        "x-ms-date": _rfc1123(),
    }
    if extra:
        h.update(extra)
    return h

def _request(url, method="GET", data: bytes | None = None, headers=None):
    req = urllib.request.Request(url, data=data, headers=headers or {})
    if method not in ("GET", "POST"):
        req.get_method = lambda: method
    with urllib.request.urlopen(req, timeout=60) as resp:
        return resp.getcode(), resp.read()

def _ensure_share(share: str):
    url = f"{FILE_ENDPOINT}/{urllib.parse.quote(share, safe='')}?restype=share&{SAS}"
    try:
        _request(url, method="PUT", data=b"", headers=_headers({"Content-Length": "0"}))
    except urllib.error.HTTPError as e:
        if e.code != 409:
            raise

def _ensure_directory(share: str, folder: str):
    if not folder:
        return
    parts = [p for p in folder.split("/") if p]
    cur = ""
    for p in parts:
        cur = f"{cur}/{p}" if cur else p
        url = f"{FILE_ENDPOINT}/{urllib.parse.quote(share, safe='')}/{urllib.parse.quote(cur, safe='/')}?restype=directory&{SAS}"
        # Mandatory file headers for directory create:
        hdrs = _headers({
            "Content-Length": "0",
            "x-ms-file-attributes": "None",
            "x-ms-file-creation-time": "now",
            "x-ms-file-last-write-time": "now",
            "x-ms-file-permission": "inherit",
        })
        try:
            _request(url, method="PUT", data=b"", headers=hdrs)
        except urllib.error.HTTPError as e:
            if e.code != 409:
                raise

def _create_file(share: str, folder: str, file_name: str, length: int):
    base = f"{FILE_ENDPOINT}/{urllib.parse.quote(share, safe='')}"
    if folder:
        base += f"/{urllib.parse.quote(folder, safe='/')}"
    base += f"/{urllib.parse.quote(file_name, safe='')}"
    url_create = f"{base}?{SAS}"
    # Mandatory headers for file create:
    hdrs = _headers({
        "x-ms-type": "file",
        "x-ms-content-length": str(length),
        "Content-Length": "0",
        "x-ms-file-attributes": "None",
        "x-ms-file-creation-time": "now",
        "x-ms-file-last-write-time": "now",
        "x-ms-file-permission": "inherit",
    })
    _request(url_create, method="PUT", data=b"", headers=hdrs)
    return base  # URL without SAS

def _upload_range(share: str, folder: str, file_name: str, data: bytes, start: int = 0):
    end = start + len(data) - 1
    base = f"{FILE_ENDPOINT}/{urllib.parse.quote(share, safe='')}"
    if folder:
        base += f"/{urllib.parse.quote(folder, safe='/')}"
    base += f"/{urllib.parse.quote(file_name, safe='')}"
    url_range = f"{base}?comp=range&{SAS}"
    hdrs = _headers({
        "x-ms-range": f"bytes={start}-{end}",
        "x-ms-write": "update",
        "Content-Length": str(len(data)),
    })
    _request(url_range, method="PUT", data=data, headers=hdrs)
    return base

app = func.FunctionApp(http_auth_level=func.AuthLevel.FUNCTION)

@app.function_name(name="UploadFileHttp")
@app.route(route="UploadFileHttp", methods=[func.HttpMethod.POST])
def upload_file_http(req: func.HttpRequest) -> func.HttpResponse:
    try:
        body = req.get_json()
    except ValueError:
        return func.HttpResponse("Body must be JSON.", status_code=400)

    share     = body.get("share", "dummy-contracts")
    folder    = body.get("folder", "guest-uploads")
    file_name = body.get("fileName", "upload.txt")
    b64       = body.get("base64")
    if not b64:
        return func.HttpResponse("Provide 'base64'.", status_code=400)

    try:
        data = base64.b64decode(b64)
        _ensure_share(share)
        _ensure_directory(share, folder)
        url_no_sas = _create_file(share, folder, file_name, len(data))
        _upload_range(share, folder, file_name, data, start=0)

        return func.HttpResponse(
            json.dumps({
                "ok": True,
                "share": share,
                "path": (f"{folder}/" if folder else "") + file_name,
                "url": url_no_sas,
                "urlWithSas": f"{url_no_sas}?{SAS}"
            }),
            mimetype="application/json",
            status_code=200
        )
    except Exception as e:
        return func.HttpResponse(f"Error: {e}", status_code=500)
