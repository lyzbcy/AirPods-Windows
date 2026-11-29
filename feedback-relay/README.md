# AirPods Buddy feedback-only relay

- Public endpoint: `https://111.231.25.152:8443/airpods-feedback/feedback` (POST JSON content and optional attachment); `/airpods-feedback/health` is read-only.
- Local server: `127.0.0.1:18785`; systemd `airpods-feedback-relay.service`. Dedicated nginx snippet inside existing TLS server, exact paths only. Existing analytics service is independent.
- Secret: root-owned mode 600 environment file `/etc/airpods-feedback-relay.env`; never copy into a client or repository. Service does not persist messages or attachments.
- Input: fixed product/version prefix, <=3900 UTF-8 bytes text, <=128 KiB attachment, <=256 KiB request. Limits: 2/min/IP, 6/min total, 4 concurrent connections. Service returns `ok` only after required upstream receipts; `nofile` means text succeeded but file did not.
- Offline: `python -B -m unittest -v test_service.py` from this directory; client `powershell -NoProfile -File tests/feedback_relay_worker_test.ps1` and `python tests/feedback_consent_test.py` from root. Tests use fake upstream and synthetic content.
- Deploy on authorized server: copy source and unit, install root-only env via stdin, start service, read local health, add exact nginx include after backup, `nginx -t` then reload. Verify public TLS health and synthetic receipt; confirm analytics PID unchanged. Do not log request data. For rollback remove only this include, nginx test/reload, stop/disable this service; retain root-owned config and source for controlled recovery.
