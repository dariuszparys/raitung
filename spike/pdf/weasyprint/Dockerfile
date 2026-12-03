# WeasyPrint for the carrier PDFs of the spike. It runs in a container because it needs
# Pango and HarfBuzz, which are awkward to load on macOS.
FROM python:3.12-slim-trixie
RUN apt-get update \
 && apt-get install -y --no-install-recommends fontconfig fonts-dejavu-core libharfbuzz0b libharfbuzz-subset0 libpango-1.0-0 libpangoft2-1.0-0 \
 && rm -rf /var/lib/apt/lists/* \
 && pip install --no-cache-dir weasyprint==70.0
ENTRYPOINT ["weasyprint"]
