<?xml version="1.0" encoding="utf-8"?>
<!--
  Builds Strings.qps-ploc.resx, the pseudo-language, from Strings.resx (#1313). Every value is
  wrapped in ⟦ ⟧, with its placeholders ({0}) and access-key underscores untouched, so any text
  QuickMail shows or speaks without the brackets did not come from Strings: it is still
  hard-coded English. Start QuickMail with the pseudoLocale flag to use it. Generated at build time into obj/; never edited
  or checked in.
-->
<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
  <xsl:output method="xml" encoding="utf-8" indent="no"/>

  <xsl:template match="@*|node()">
    <xsl:copy><xsl:apply-templates select="@*|node()"/></xsl:copy>
  </xsl:template>

  <xsl:template match="/root/data/value/text()">
    <xsl:value-of select="concat('&#x27E6;', ., '&#x27E7;')"/>
  </xsl:template>

  <!-- An Alt letter (a key ending in "Letter") is a key, not text: wrapped, it would match no key
       press and the window's Alt shortcuts would stop working in the pseudo-language. -->
  <xsl:template match="/root/data[substring(@name, string-length(@name) - 5) = 'Letter']/value/text()" priority="1">
    <xsl:value-of select="."/>
  </xsl:template>

  <!-- Comments are for translators; the pseudo-language needs none. -->
  <xsl:template match="/root/data/comment"/>
</xsl:stylesheet>
