import json
import logging
import urllib.request
import urllib.error
import urllib.parse
import azure.functions as func

# ---- HARD-CODED SAS CONNECTION (yours) ----
CONN = (
    "BlobEndpoint=https://st10457025cldv6212.blob.core.windows.net/;"
    "QueueEndpoint=https://st10457025cldv6212.queue.core.windows.net/;"
    "FileEndpoint=https://st10457025cldv6212.file.core.windows.net/;"
    "TableEndpoint=https://st10457025cldv6212.table.core.windows.net/;"
    "SharedAccessSignature=sv=2024-11-04&ss=bfqt&srt=sco&sp=rwdlacupiytfx&se=2025-12-25T21:02:20Z&st=2025-10-06T12:47:20Z&spr=https&sig=p%2FrSqh5XWkFGJIcw6sGjg1%2BxTxlmLrmcDEYXnRNYmU8%3D"
)

# ---- helpers to extract parts from the connection string ----
def _get(conn: str, key: str) -> str:
    for seg in conn.split(";"):
        if seg.startswith(key + "="):
            return seg.split("=", 1)[1]
    return ""

TABLE_ENDPOINT = _get(CONN, "TableEndpoint").rstrip("/")
SAS = _get(CONN, "SharedAccessSignature")  # begins with sv=...

def _headers(json_body=True, extra=None):
    h = {
        "x-ms-version": "2019-02-02",
        "Accept": "application/json;odata=nometadata",
    }
    if json_body:
        h["Content-Type"] = "application/json"
    if extra:
        h.update(extra)
    return h

def _request(url, method="GET", data: bytes | None = None, headers=None):
    req = urllib.request.Request(url, data=data, headers=headers or {})
    if method != "GET" and method != "POST":
        # allow PUT / MERGE
        req.get_method = lambda: method
    with urllib.request.urlopen(req, timeout=30) as resp:
        return resp.getcode(), resp.read()

def _ensure_table(table: str):
    # POST https://{acct}.table.core.windows.net/Tables?{sas} {"TableName":"<name>"}
    url = f"{TABLE_ENDPOINT}/Tables?{SAS}"
    body = json.dumps({"TableName": table}).encode("utf-8")
    try:
        _request(url, method="POST", data=body, headers=_headers())
    except urllib.error.HTTPError as e:
        # 409 means it already exists — safe to ignore
        if e.code != 409:
            raise

def _insert_or_merge(table: str, entity: dict):
    # Try INSERT first:
    # POST https://{acct}.table.core.windows.net/<table>?{sas}
    url_insert = f"{TABLE_ENDPOINT}/{table}?{SAS}"
    body = json.dumps(entity).encode("utf-8")
    try:
        code, _ = _request(url_insert, method="POST", data=body, headers=_headers())
        if code in (201, 204, 200):
            return
    except urllib.error.HTTPError as e:
        if e.code != 409:  # 409 = entity exists
            raise
    # If exists, MERGE (upsert):
    # MERGE https://{acct}.table.core.windows.net/<table>(PartitionKey='<pk>',RowKey='<rk>')?{sas}
    pk = urllib.parse.quote(entity["PartitionKey"], safe="")
    rk = urllib.parse.quote(entity["RowKey"], safe="")
    url_merge = f"{TABLE_ENDPOINT}/{table}(PartitionKey='{pk}',RowKey='{rk}')?{SAS}"
    headers = _headers()
    headers["If-Match"] = "*"
    _request(url_merge, method="MERGE", data=body, headers=headers)

app = func.FunctionApp(http_auth_level=func.AuthLevel.FUNCTION)

@app.function_name(name="StoreToTableHttp")
@app.route(route="StoreToTableHttp", methods=[func.HttpMethod.POST, func.HttpMethod.GET])
def store_to_table_http(req: func.HttpRequest) -> func.HttpResponse:
    logging.info("StoreToTableHttp (REST) invoked")

    # Parse input
    try:
        body = req.get_json()
    except ValueError:
        body = {}
    table = body.get("table") or req.params.get("table") or "Customers"
    pk = body.get("pk") or req.params.get("pk") or "CUSTOMER"
    rk = body.get("rk") or req.params.get("rk")
    if not rk:
        import uuid
        rk = uuid.uuid4().hex

    # Build entity for Tables API (PartitionKey/RowKey are required)
    entity = {"PartitionKey": pk, "RowKey": rk}
    for k, v in body.items():
        if k not in ("table", "pk", "rk") and v is not None:
            entity[k] = v

    try:
        _ensure_table(table)
        _insert_or_merge(table, entity)
    except Exception as e:
        logging.exception("Table operation failed")
        return func.HttpResponse(f"Error: {e}", status_code=500)

    return func.HttpResponse(
        json.dumps({"ok": True, "table": table, "pk": pk, "rk": rk}),
        status_code=200,
        mimetype="application/json",
    )
