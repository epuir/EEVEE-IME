#import "EEProjectDocuments.h"
#include <libxml/parser.h>
#include <zlib.h>
#include <cstring>

// Read only allowlisted XML parts in memory. No extraction, relationship
// traversal, Office automation, macro evaluation, or formula evaluation.
namespace {
constexpr NSUInteger maxArchive=8*1024*1024, maxPart=4*1024*1024, maxText=512*1024;
uint32_t u16(const uint8_t *p) { return p[0] | (uint32_t(p[1])<<8); }
uint32_t u32(const uint8_t *p) { return u16(p) | (u16(p+2)<<16); }
BOOL wanted(NSString *name, BOOL word) {
    if (word) return [name isEqual:@"word/document.xml"];
    return [name isEqual:@"xl/sharedStrings.xml"] ||
        [name rangeOfString:@"\\Axl/worksheets/sheet[1-9][0-9]{0,2}\\.xml\\z" options:NSRegularExpressionSearch].location!=NSNotFound;
}
NSDictionary *parts(NSData *data, BOOL word) {
    size_t length=data.length;
    if (length<22 || length>maxArchive) return nil;
    const uint8_t *bytes=(const uint8_t *)data.bytes;
    size_t end=length-22;
    while (end && length-end<=65557 && u32(bytes+end)!=0x06054b50) --end;
    if (!end || length-end>65557) return nil;
    const auto *tail=bytes+end;
    uint32_t count=u16(tail+10);
    size_t pos=u32(tail+16);
    if (u32(tail+4) || count>4096 || u16(tail+8)!=count || end+22+u16(tail+20)!=length ||
        pos>end || pos+u32(tail+12)!=end) return nil;
    const size_t boundary=pos;
    NSMutableDictionary *result=[NSMutableDictionary dictionary];
    size_t budget=12*1024*1024;
    for (uint32_t i=0;i<count;++i) {
        if (pos+46>end) return nil;
        const auto *entry=bytes+pos;
        size_t n=u16(entry+28);
        pos+=46+n+u16(entry+30)+u16(entry+32);
        if (u32(entry)!=0x02014b50 || !n || n>1024 || pos>end) return nil;
        NSString *name=[[NSString alloc] initWithBytes:entry+46 length:n encoding:NSUTF8StringEncoding];
        if (!name || !wanted(name,word)) continue;
        size_t at=u32(entry+42), packed=u32(entry+20), size=u32(entry+24);
        uint32_t method=u16(entry+10);
        if (result[name] || result.count>=33 || (u16(entry+8)&1) || !size || size>maxPart || size>budget ||
            at+30+n>boundary || (method!=0 && method!=8)) return nil;
        const auto *header=bytes+at;
        if (u32(header)!=0x04034b50 || (u16(header+6)&1) || u16(header+8)!=method ||
            u16(header+26)!=n || memcmp(header+30,entry+46,n)) return nil;
        at+=30+n+u16(header+28);
        if (at+packed>boundary) return nil;
        NSMutableData *xml=[NSMutableData dataWithLength:size];
        if (method==0) {
            if (size!=packed) return nil;
            memcpy(xml.mutableBytes,bytes+at,size);
        } else {
            z_stream stream{};
            stream.next_in=const_cast<Bytef *>(bytes+at);
            stream.avail_in=(uInt)packed;
            stream.next_out=(Bytef *)xml.mutableBytes;
            stream.avail_out=(uInt)size;
            if (inflateInit2(&stream,-MAX_WBITS)!=Z_OK) return nil;
            int status=inflate(&stream,Z_FINISH);
            inflateEnd(&stream);
            if (status!=Z_STREAM_END || stream.total_out!=size || stream.total_in!=packed) return nil;
        }
        if (crc32(0,(const Bytef *)xml.bytes,(uInt)size)!=u32(entry+16)) return nil;
        budget-=size;
        result[name]=xml;
    }
    return pos==end ? result.copy : nil;
}
BOOL named(xmlNode *node,const char *name) {
    return node->type==XML_ELEMENT_NODE && xmlStrEqual(node->name,BAD_CAST name);
}
NSString *prop(xmlNode *node,const char *key) {
    xmlChar *p=xmlGetProp(node,BAD_CAST key);
    if (!p) return @"";
    NSString *s=[NSString stringWithUTF8String:(const char *)p];
    xmlFree(p);
    return s ?: @"";
}
void textRuns(xmlNode *node,NSMutableString *out,const char *tag) {
    for (; node && out.length<8192;node=node->next) {
        if (named(node,tag)) {
            for (auto *child=node->children;child;child=child->next)
                if (child->type==XML_TEXT_NODE && child->content && xmlStrlen(child->content)<24576)
                    [out appendString:[NSString stringWithUTF8String:(const char *)child->content] ?: @""];
        } else if (named(node,"r")) {
            BOOL hidden=NO;
            for (auto *run=node->children;run;run=run->next)
                if (named(run,"rPr")) for (auto *p=run->children;p;p=p->next) if (named(p,"vanish")) hidden=YES;
            if (!hidden) textRuns(node->children,out,tag);
        }
    }
}
void walk(xmlNode *node,NSString *part,NSMutableArray *shared,NSMutableString *output) {
    for (; node && output.length<maxText;node=node->next) {
        if (node->type!=XML_ELEMENT_NODE || named(node,"del") || named(node,"instrText") ||
            (named(node,"row") && [prop(node,"hidden") isEqual:@"1"])) continue;
        if (named(node,"p") && [part isEqual:@"word/document.xml"]) {
            NSMutableString *s=[NSMutableString string];
            textRuns(node->children,s,"t");
            if (s.length) [output appendFormat:@"%@\n",s];
        } else if (named(node,"si") && [part isEqual:@"xl/sharedStrings.xml"]) {
            if (shared.count>=65536) return;
            NSMutableString *s=[NSMutableString string];
            textRuns(node->children,s,"t");
            [shared addObject:s];
        } else if (named(node,"c") && [part hasPrefix:@"xl/worksheets/"]) {
            NSString *cell=prop(node,"r"), *type=prop(node,"t");
            if ([cell rangeOfString:@"\\A[A-Z]{1,3}[1-9][0-9]{0,6}\\z" options:NSRegularExpressionSearch].location==NSNotFound) continue;
            NSMutableString *s=[NSMutableString string];
            if ([type isEqual:@"inlineStr"]) {
                for (auto *c=node->children;c;c=c->next) if (named(c,"is")) textRuns(c->children,s,"t");
            } else textRuns(node->children,s,"v");
            if ([type isEqual:@"s"]) {
                if ([s rangeOfString:@"\\A[0-9]{1,5}\\z" options:NSRegularExpressionSearch].location==NSNotFound ||
                    (NSUInteger)s.integerValue>=shared.count) continue;
                s=shared[s.integerValue];
            }
            if (s.length) [output appendFormat:@"%@ %@  %@\n",part.lastPathComponent.stringByDeletingPathExtension,cell,s];
        } else walk(node->children,part,shared,output);
    }
}
BOOL readPart(NSString *part,NSData *data,NSMutableArray *shared,NSMutableString *text) {
    if (!data.length || data.length>maxPart || memchr(data.bytes,0,data.length)) return NO;
    for (NSString *tag in @[@"<!DOCTYPE",@"<!ENTITY"])
        if ([data rangeOfData:[tag dataUsingEncoding:NSUTF8StringEncoding] options:0 range:NSMakeRange(0,data.length)].location!=NSNotFound) return NO;
    xmlDocPtr doc=xmlReadMemory((const char *)data.bytes,(int)data.length,nullptr,"UTF-8",
        XML_PARSE_NONET|XML_PARSE_NOERROR|XML_PARSE_NOWARNING|XML_PARSE_COMPACT);
    if (!doc) return NO;
    BOOL ok=!doc->intSubset && !doc->extSubset;
    if (ok) walk(xmlDocGetRootElement(doc),part,shared,text);
    xmlFreeDoc(doc);
    return ok;
}
}

BOOL EEProjectOffice(NSString *name) {
    return [@[@"docx",@"xlsx"] containsObject:name.pathExtension.lowercaseString];
}
NSString *EEProjectOfficeText(NSData *data, NSString *name) {
    if (!EEProjectOffice(name)) return nil;
    NSDictionary *files=parts(data,[name.pathExtension.lowercaseString isEqual:@"docx"]);
    if (!files.count) return nil;
    NSMutableString *text=[NSMutableString string];
    NSMutableArray *shared=[NSMutableArray array];
    for (NSString *file in [files.allKeys sortedArrayUsingSelector:@selector(compare:)])
        if (!readPart(file,files[file],shared,text)) return nil;
    return text;
}
BOOL EETestProjectDocuments(void) {
    NSMutableString *text=[NSMutableString string];
    NSMutableArray *shared=[NSMutableArray array];
    auto read=^BOOL(NSString *file,NSString *xml){
        return readPart(file,[xml dataUsingEncoding:NSUTF8StringEncoding],shared,text);
    };
    return read(@"word/document.xml",@"<document><p><r><t>验收说明</t></r><del><r><t>旧稿</t></r></del></p></document>") &&
        read(@"xl/sharedStrings.xml",@"<sst><si><t>样本</t></si></sst>") &&
        read(@"xl/worksheets/sheet1.xml",@"<worksheet><row><c r='A1' t='s'><v>0</v></c><c r='B1'><f>1+1</f><v>2</v></c></row></worksheet>") &&
        [text isEqual:@"验收说明\nsheet1 A1  样本\nsheet1 B1  2\n"] &&
        !read(@"word/document.xml",@"<!DOCTYPE document><document/>") &&
        !EEProjectOfficeText([NSMutableData dataWithLength:70],@"sample.docx");
}
