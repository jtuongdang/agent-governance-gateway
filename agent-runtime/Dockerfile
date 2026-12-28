FROM python:3.12-slim
WORKDIR /app
COPY src/ .
USER 65534:65534
ENTRYPOINT ["python","-m","agent_runtime.cli"]
