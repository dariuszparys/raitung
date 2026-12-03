#!/bin/sh
# Checks the xsl:function definitions of the XRechnung rules (CII) one by one against Saxon:
# builds a stylesheet from the rule file that contains the 14 functions and the global variables
# they use unchanged, and evaluates numerics/functions-cases.txt with it.
# Result: numerics/functions-expected-saxon.txt. Needs Docker and oracle/fetch.sh.
set -eu
cd "$(dirname "$0")/.."
mkdir -p out
python3 -I - <<'PY'
import pathlib, re
from xml.sax.saxutils import quoteattr
sch = pathlib.Path('.tools/xr-schematron/schematron/cii/XRechnung-CII-validation.sch').read_text(encoding='utf-8')
common = pathlib.Path('.tools/xr-schematron/schematron/common.sch').read_text(encoding='utf-8')
functions = re.findall(r'<(?:xsl:)?function\b.*?</(?:xsl:)?function>', sch, flags=re.S)
# xsl:evaluate only sees public functions; apart from that the text of the rule file stays unchanged.
functions = [re.sub(r'^<((?:xsl:)?function)\b', r'<\1 visibility="public"', f) for f in functions]
body = '\n'.join(functions)
variables = []
for name, value in re.findall(r'<let\s+name="([^"]+)"\s+value="([^"]*)"', sch + common, flags=re.S):
    if re.search(r'\$' + re.escape(name) + r'\b', body) and name not in [v[0] for v in variables]:
        variables.append((name, value))
namespaces = dict(re.findall(r'<ns\s+prefix="([^"]+)"\s+uri="([^"]+)"', sch, flags=re.S))
namespaces.update({p: u for u, p in re.findall(r'<ns\s+uri="([^"]+)"\s+prefix="([^"]+)"', sch, flags=re.S)})
harness = pathlib.Path('oracle/xpath-oracle.xsl').read_text(encoding='utf-8')
declarations = ' '.join(f'xmlns:{p}={quoteattr(u)}' for p, u in sorted(namespaces.items()))
harness = harness.replace('xmlns:f="urn:rechnungswerk:spike"', 'xmlns:f="urn:rechnungswerk:spike" ' + declarations, 1)
extra = '\n'.join(f'<xsl:variable name="{n}" select="{v}"/>' for n, v in variables) + '\n' + body
harness = harness.replace('</xsl:stylesheet>', extra + '\n</xsl:stylesheet>')
pathlib.Path('out/functions-oracle.xsl').write_text(harness, encoding='utf-8')
print(f'{len(functions)} functions, {len(variables)} global variables: {", ".join(n for n, _ in variables)}')
PY
docker run --rm -v "$PWD":/w -w /w eclipse-temurin:21-jre \
  java -cp .tools/kosit/validator-1.6.3-standalone.jar net.sf.saxon.Transform \
  -s:numerics/functions-context.xml -xsl:out/functions-oracle.xsl cases=file:///w/numerics/functions-cases.txt \
  > numerics/functions-expected-saxon.txt
echo "$(wc -l < numerics/functions-expected-saxon.txt) function calls evaluated by Saxon."
