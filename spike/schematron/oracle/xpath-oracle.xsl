<?xml version="1.0" encoding="UTF-8"?>
<!--
  Evaluates every line of a case file as an XPath expression with Saxon and writes the typed result.
  The context is the root element of the source document; prefixes come from that root element.
-->
<xsl:stylesheet version="3.0"
                xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
                xmlns:xs="http://www.w3.org/2001/XMLSchema"
                xmlns:err="http://www.w3.org/2005/xqt-errors"
                xmlns:f="urn:rechnungswerk:spike"
                exclude-result-prefixes="#all">
  <xsl:output method="text" encoding="UTF-8"/>
  <xsl:param name="cases" as="xs:string"/>

  <xsl:template match="/">
    <xsl:variable name="doc" select="."/>
    <xsl:for-each select="unparsed-text-lines($cases)">
      <xsl:variable name="line" select="."/>
      <xsl:if test="normalize-space($line) != '' and not(starts-with($line, '#'))">
        <xsl:variable name="result" as="xs:string">
          <xsl:try>
            <xsl:variable name="value" as="item()*">
              <xsl:evaluate xpath="$line" context-item="$doc/*" namespace-context="$doc/*"/>
            </xsl:variable>
            <xsl:sequence select="if (empty($value)) then '()' else string-join(for $i in $value return f:describe($i), ' | ')"/>
            <xsl:catch>
              <xsl:sequence select="concat('ERROR ', local-name-from-QName($err:code))"/>
            </xsl:catch>
          </xsl:try>
        </xsl:variable>
        <xsl:value-of select="concat($line, '&#9;=&gt;&#9;', $result, '&#10;')"/>
      </xsl:if>
    </xsl:for-each>
  </xsl:template>

  <xsl:function name="f:describe" as="xs:string">
    <xsl:param name="i" as="item()"/>
    <xsl:sequence select="
      if ($i instance of element()) then concat('element(', local-name($i), ')=', string($i))
      else if ($i instance of attribute()) then concat('attribute(', local-name($i), ')=', string($i))
      else if ($i instance of text()) then concat('text()=', string($i))
      else if ($i instance of document-node()) then 'document()'
      else if ($i instance of xs:integer) then concat('integer:', string($i))
      else if ($i instance of xs:decimal) then concat('decimal:', string($i))
      else if ($i instance of xs:double) then concat('double:', string($i))
      else if ($i instance of xs:boolean) then concat('boolean:', string($i))
      else if ($i instance of xs:untypedAtomic) then concat('untypedAtomic:', string($i))
      else if ($i instance of xs:string) then concat('string:', string($i))
      else if ($i instance of xs:date) then concat('date:', string($i))
      else concat('other:', string($i))"/>
  </xsl:function>
</xsl:stylesheet>
