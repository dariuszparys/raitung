<?xml version="1.0" encoding="UTF-8"?>
<!--
  Runs Schematron rule sets that are compiled to XSLT (SVRL output) over many documents in one JVM.
  Called by eng/oracle/refresh.py with Saxon-HE 12.8: java -cp <KoSIT jar> net.sf.saxon.Transform -it -xsl:run-rules.xsl jobs=<file>

  The job file has one line per (rule set, document), tab-separated:
    <corpus> TAB <rule set name> TAB <stylesheet URI> TAB <document URI> TAB <file name>

  Output, one <run> per job line, in job order:
    <run corpus="…" file="…" ruleset="…">
      <hit kind="failed-assert|successful-report" id="…" flag="…" location="…"/>   in SVRL document order
    </run>
    <run corpus="…" file="…" ruleset="…" abort="XPTY0004" namespace="…" description="…"/>

  Each rule stylesheet is invoked with fn:transform; Saxon compiles it once and reuses it (option 'cache').
  A dynamic error of the invoked transformation is caught per document and reported with its error code.
  A document that cannot be read stops the whole run (an infrastructure failure, not an outcome).
  The description of a caught error is diagnostic output for the work directory only; message texts of the
  rules are never copied.
-->
<xsl:stylesheet version="3.0"
                xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
                xmlns:xs="http://www.w3.org/2001/XMLSchema"
                xmlns:err="http://www.w3.org/2005/xqt-errors"
                xmlns:svrl="http://purl.oclc.org/dsdl/svrl"
                exclude-result-prefixes="#all">

  <xsl:param name="jobs" as="xs:string" required="yes"/>

  <xsl:output method="xml" indent="no" encoding="UTF-8"/>

  <xsl:template name="xsl:initial-template">
    <runs>
      <xsl:for-each select="unparsed-text-lines($jobs)[normalize-space()]">
        <xsl:variable name="field" select="tokenize(., '&#9;')"/>
        <xsl:variable name="stylesheet" select="$field[3]"/>
        <xsl:variable name="document" select="$field[4]"/>
        <xsl:if test="not(doc-available($document))">
          <xsl:message terminate="yes" error-code="Q{{urn:rechnungswerk:oracle}}NODOC">Cannot read <xsl:value-of select="$document"/></xsl:message>
        </xsl:if>
        <xsl:variable name="source" select="doc($document)"/>
        <run corpus="{$field[1]}" ruleset="{$field[2]}" file="{$field[5]}">
          <xsl:try>
            <xsl:variable name="result" select="transform(map {
                'stylesheet-location': $stylesheet,
                'source-node': $source,
                'delivery-format': 'document',
                'cache': true()
              })"/>
            <xsl:variable name="svrl" select="$result?output"/>
            <xsl:if test="empty($svrl/svrl:schematron-output)">
              <xsl:attribute name="abort" select="'no-svrl'"/>
            </xsl:if>
            <xsl:for-each select="$svrl//(svrl:failed-assert | svrl:successful-report)">
              <hit kind="{local-name()}" id="{(@id, '(no id)')[1]}" flag="{@flag}" location="{@location}"/>
            </xsl:for-each>
            <xsl:catch errors="*">
              <xsl:attribute name="abort" select="if (exists($err:code)) then local-name-from-QName($err:code) else '?'"/>
              <xsl:attribute name="namespace" select="if (exists($err:code)) then namespace-uri-from-QName($err:code) else ''"/>
              <xsl:attribute name="description" select="$err:description"/>
            </xsl:catch>
          </xsl:try>
        </run>
      </xsl:for-each>
    </runs>
  </xsl:template>

</xsl:stylesheet>
