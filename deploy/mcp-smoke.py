import subprocess, json, sys, time
entry = sys.argv[1]
s = time.time()
p = subprocess.Popen(["dotnet", entry, "mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
def send(m): p.stdin.write(json.dumps(m) + "\n"); p.stdin.flush()
def recv(want):
    while True:
        line = p.stdout.readline()
        if not line: sys.exit(f"server closed stdout (exit {p.poll()})")
        m = json.loads(line)
        if m.get("id") == want: return m
send({"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"smoke","version":"1"}}})
print("initialize:", recv(1)["result"]["serverInfo"], f"{time.time()-s:.2f}s")
send({"jsonrpc":"2.0","method":"notifications/initialized"})
send({"jsonrpc":"2.0","id":2,"method":"tools/list"})
tools = [t["name"] for t in recv(2)["result"]["tools"]]
print("tools:", tools)
assert "run_check" in tools and "get_task" in tools
send({"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_task","arguments":{}}})
print(recv(3)["result"]["content"][0]["text"][:160])
p.stdin.close(); p.wait(15)
