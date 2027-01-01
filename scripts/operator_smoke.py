"""Authenticated v1 contract checks shared by both API smoke runs."""
import json
import urllib.error
import urllib.request
import uuid


def requests(base, operator):
    def call(method, path, data=None, status=200, token=operator):
        headers = {"Content-Type": "application/json"}
        if token:
            headers["Authorization"] = f"Bearer {token}"
        request = urllib.request.Request(base + "/api/v1/" + path,
                                         None if data is None else json.dumps(data).encode(),
                                         headers=headers, method=method)
        try:
            response = urllib.request.urlopen(request, timeout=10)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            body = response.read()
            if response.status != status:
                raise AssertionError(f"{method} {path} expected {status}, got {response.status}: {body[:300]}")
            return json.loads(body) if body and status < 400 else None

    return call


def verify(base, operator, reader):
    call = requests(base, operator)

    def token_of(value):
        return {"concurrencyToken": value["concurrencyToken"]}

    assert call("GET", "session") == {"canOperate": True}
    assert call("GET", "session", token=reader) == {"canOperate": False}
    call("GET", "session", status=401, token="wrong")
    call("GET", "jobs", status=401, token=None)
    call("GET", "history/settings", status=401, token=None)
    assert not call("GET", "history/settings", token=reader).get("dashboardUrl")
    call("GET", "jobs?limit=101", status=422)
    call("GET", "jobs?offset=-1", status=422)
    call("GET", "recipes", status=401, token=None)
    call("GET", "devices", status=401, token="wrong")
    call("POST", "recipes", {"name": "Denied"}, 403, reader)
    assert call("GET", "recipes", token=reader) == []
    call("GET", "recipes?limit=101", status=422)
    call("GET", f"versions/{uuid.uuid4()}", status=404)
    call("POST", "recipes", {"name": "Bad", "status": "published"}, 400)
    call("POST", "recipes", {"name": "Bad", "targetOriginalGravity": 1.000001}, 422)
    call("POST", "recipes", {"name": "Bad", "ingredients": [None]}, 422)

    step = dict(order=1, name="Primary", phase="fermentation", targetC=18.125, toleranceC=0.2,
                controlMode="auto", timingMode="fromTarget", durationSeconds=600, stabilisationSeconds=60)
    profile = dict(name="Ale", steps=[step])
    draft = call("POST", "recipes", {"name": "Simple", "profile": profile}, 201)
    version = "versions/" + draft["id"]
    batch_input = {"recipeVersionId": draft["id"], "batchName": "First"}
    call("POST", "batches", batch_input, 422)
    call("POST", "jobs", {"batchId": str(uuid.UUID(int=0)), "deviceId": str(uuid.uuid4())}, 400)
    call("POST", "jobs", {"batchId": draft["id"], "deviceId": str(uuid.uuid4())}, 422)
    published = call("POST", version + "/publish", token_of(draft))
    call("PUT", version + "/profile", dict(published, profile=None), 409)
    assert call("GET", version)["status"] == "published"
    batch = call("POST", "batches", batch_input, 201)
    batches = "batches/" + batch["id"]
    assert call("GET", "batches?recipeVersionId=" + draft["id"]) == [batch]
    edit = dict(version=0, batchName="Updated", batchNumber="01", notes=None)
    assert call("PUT", batches, edit)["version"] == 1
    call("PUT", batches, edit, 409)

    device = call("POST", "devices", dict(name="Tank", platform="Pi", firmwareVersion="1", protocolVersion=1), 201)
    devices = "devices/" + device["id"]
    assert call("GET", devices) == device
    call("POST", "live/negotiate?negotiateVersion=1", status=401, token=None)
    call("POST", "live/negotiate?negotiateVersion=1", status=401, token="wrong")
    snapshot = call("GET", devices + "/snapshot", token=reader)
    assert not snapshot["online"] and snapshot["report"] is None and snapshot["latest"] is None
    period = "?from=2026-01-01T00:00:00Z&to=2026-01-02T00:00:00Z"
    assert call("GET", devices + "/readings" + period) == []
    call("GET", devices + "/readings" + period + "&limit=101", status=422)
    call("GET", devices + "/buckets" + period + "&minutes=1", status=422)
    assert call("GET", devices + "/buckets" + period + "&minutes=5") == []
    call("GET", f"jobs/{uuid.uuid4()}/events", status=404)
    call("GET", devices + "/availability", status=401, token=None)
    availability = call("GET", devices + "/availability", token=reader)
    assert availability["deviceId"] == device["id"] and availability["online"] is False
    assert availability.get("lastSeenUtc") is None
    assert call("GET", "devices") == [device]
    call("PUT", devices, dict(version=0, name="Tank B"))
    call("PUT", devices, dict(version=0, name="Stale"), 409)
    policy = call("GET", devices + "/policy")
    assert policy["lossMode"] == "pause" and policy["lastAcknowledgedRevision"] is None
    setting = dict(token_of(policy), lossMode="continue", lossTimeoutSeconds=30, continueMaxOfflineSeconds=600)
    call("PUT", devices + "/policy", dict(setting, lossTimeoutSeconds=14), 422)
    call("PUT", devices + "/policy", dict(setting, continueMaxOfflineSeconds=29), 422)
    changed = call("PUT", devices + "/policy", setting)
    assert changed["revisionNumber"] == 2 and changed["lastAcknowledgedRevision"] is None
    call("PUT", devices + "/policy", setting, 409)
    call("POST", "jobs", dict(deviceId=device["id"], batchId=batch["id"]), 409)
    call("DELETE", batches + "?version=0", status=409)
    call("DELETE", batches + "?version=1", status=204)
    call("DELETE", devices + "?version=1", status=204)
    assert not call("GET", "devices") and not call("GET", "batches")

    unsupported = call("POST", "devices", dict(name="Future", platform="Pi", firmwareVersion="1", protocolVersion=2), 201)
    path = "devices/" + unsupported["id"] + "/policy"
    initial = call("GET", path)
    call("PUT", path, dict(setting, **token_of(initial)), 422)
    assert call("GET", path) == initial

    step_id, hop_id = str(uuid.uuid4()), str(uuid.uuid4())
    linked = dict(name="Amber", targetOriginalGravity=1.05321, batchVolumeMl=20000,
                  profile=dict(name="Ale", steps=[dict(step, id=step_id)]),
                  ingredients=[dict(id=hop_id, name="Cascade", order=1, category="hop",
                                    additionStage="fermentation", fermentationStepId=step_id,
                                    hop=dict(massGrams=42.123, form="pellet"))],
                  processSteps=[dict(order=1, phase="mash", name="Mash", targetC=66.123)],
                  targetWater=dict(calciumMgPerL=45.123),
                  packaging=dict(method="bottle", primingIngredientId=hop_id))
    full = call("POST", "recipes", linked, 201)
    version = "versions/" + full["id"]
    assert call("GET", version) == full
    original = full["content"]
    updated = dict(original["profile"], steps=[dict(original["profile"]["steps"][0], targetC=19.123)])
    token = call("PUT", version + "/profile", dict(token_of(full), profile=updated))
    call("PUT", version + "/profile", dict(token, profile=None), 422)
    metadata = dict(name="MÄRZEN", description="Draft", notes="Sample")
    call("PUT", version + "/metadata", dict(token_of(full), **metadata), 409)
    token = call("PUT", version + "/metadata", dict(token, **metadata))
    assert call("GET", version)["content"] == dict(original, profile=updated, **metadata)
    assert call("GET", "recipes?search=m%C3%A4rzen")[0]["id"] == full["id"]
    assert not call("GET", "recipes?search=M%C3%84RZEN&offset=1")
    second = dict(step, name="Condition", order=1, phase="conditioning", targetC=12,
                  id=str(uuid.uuid4()), timingMode="fromStageStart")
    changed = dict(updated, steps=[second, dict(updated["steps"][0], order=2)])
    metadata["name"] = "Full amber"
    combined = dict(token, **metadata, profile=changed)
    call("PUT", version + "/draft", dict(combined, profile=dict(changed, steps=[second])), 422)
    call("PUT", version + "/draft", dict(combined, profile=dict(changed,
         steps=[dict(second, reachTimeoutSeconds=1), changed["steps"][1]])), 422)
    assert call("GET", version)["concurrencyToken"] == token["concurrencyToken"]
    token = call("PUT", version + "/draft", combined)
    call("PUT", version + "/draft", combined, 409)
    stored = call("GET", version)["content"]
    assert dict(stored, profile=original["profile"]) == dict(original, **metadata)
    assert stored["profile"]["steps"][1]["id"] == step_id
    assert call("GET", "recipes?search=AMBER&allVersions=true")[0]["id"] == full["id"]
    token = call("POST", version + "/publish", token)
    call("PUT", version + "/draft", dict(combined, **token), 409)
    copy = call("POST", version + "/duplicate", dict(token, name="Copy"), 201)
    assert copy["recipeId"] != full["recipeId"]
    assert copy["content"]["ingredients"][0]["fermentationStepId"] == copy["content"]["profile"]["steps"][1]["id"] != step_id
    assert copy["content"]["ingredients"][0]["id"] == copy["content"]["packaging"]["primingIngredientId"] != hop_id
    revision = call("POST", version + "/draft", dict(token, name="Second"), 201)
    assert revision["revisionNumber"] == 2 and revision["recipeId"] == full["recipeId"]
    assert len(call("GET", f"recipes/{full['recipeId']}/versions")) == 2
    assert len(call("GET", "recipes?offset=1&limit=1")) == 1
    call("POST", version + "/archive", token, 409)
    call("POST", "versions/" + revision["id"] + "/archive", token_of(revision), 204)
    call("POST", "versions/" + revision["id"] + "/publish", token_of(revision), 409)
    assert len(call("GET", "recipes")) == 2 and len(call("GET", "recipes?includeArchived=true")) == 3
    print("Authenticated v1 recipe, batch, device, policy and blocked job requests passed")
