import json
import logging
import time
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

BLOB_ENDPOINT = _get(CONN, "BlobEndpoint").rstrip("/")
SAS = _get(CONN, "SharedAccessSignature")  # starts with sv=...

def _date_hdr():
    # RFC1123 GMT
    return time.strftime("%a, %d %b %Y %H:%M:%S GMT", time.gmtime())

def _headers(extra=None):
    h = {
        "x-ms-version": "2020-10-02",
        "x-ms-date": _date_hdr(),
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

def _ensure_container(container: str):
    # PUT .../<container>?restype=container&{sas}
    url = f"{BLOB_ENDPOINT}/{urllib.parse.quote(container, safe='')}"
    url = f"{url}?restype=container&{SAS}"
    try:
        _request(url, method="PUT", data=b"", headers=_headers({"Content-Length": "0"}))
    except urllib.error.HTTPError as e:
        if e.code != 409:  # 409 = already exists
            raise

def _put_blob(container: str, blob_name: str, data: bytes, content_type: str):
    # PUT block blob: .../<container>/<blob>?{sas}
    path = f"{BLOB_ENDPOINT}/{urllib.parse.quote(container, safe='')}/{urllib.parse.quote(blob_name, safe='/')}"
    url = f"{path}?{SAS}"
    headers = _headers({
        "x-ms-blob-type": "BlockBlob",
        "Content-Type": content_type,
        "Content-Length": str(len(data)),
    })
    _request(url, method="PUT", data=data, headers=headers)
    return path  # URL without SAS

app = func.FunctionApp(http_auth_level=func.AuthLevel.FUNCTION)

@app.function_name(name="UploadBlobHttp")
@app.route(route="UploadBlobHttp", methods=[func.HttpMethod.POST])
def upload_blob_http(req: func.HttpRequest) -> func.HttpResponse:
    logging.info("UploadBlobHttp invoked")
    try:
        body = req.get_json()
    except ValueError:
        return func.HttpResponse("Body must be JSON.", status_code=400)

    container   = body.get("container", "product-images")
    blob_name   = body.get("blobName", "test/hello.txt")
    b64         = body.get("base64")
    contentType = body.get("contentType", "application/octet-stream")
    if not b64:
        return func.HttpResponse("Provide 'base64'.", status_code=400)

    try:
        import base64
        data = base64.b64decode(b64)
        _ensure_container(container)
        url_no_sas = _put_blob(container, blob_name, data, contentType)
        # return both public path and a 1:1 testable SAS link
        return func.HttpResponse(
            json.dumps({
                "ok": True,
                "container": container,
                "blobName": blob_name,
                "url": url_no_sas,
                "urlWithSas": f"{url_no_sas}?{SAS}"
            }),
            mimetype="application/json",
            status_code=200
        )
    except Exception as e:
        logging.exception("Blob upload failed")
        return func.HttpResponse(f"Error: {e}", status_code=500)
