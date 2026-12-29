#import "EEProjectAssets.h"
#include <vector>
#include <cstring>
#include <initializer_list>

namespace {
BOOL clean(NSString *s) {
    return [s isKindOfClass:NSString.class] && s.length && s.length<=96 &&
        [s rangeOfCharacterFromSet:NSCharacterSet.controlCharacterSet].location==NSNotFound &&
        ![s containsString:@"\\"] && ![s hasPrefix:@"/"] && ![s containsString:@".."];
}
NSArray *names(NSArray *values) {
    NSMutableOrderedSet *out=[NSMutableOrderedSet orderedSet];
    for (NSString *v in values) if (clean(v)) {
        [out addObject:v];
        if (out.count>=128) break;
    }
    return [out.array sortedArrayUsingSelector:@selector(compare:)];
}

// Spine 3.8 has no standalone animation directory. Validate each section
// before exposing a name. A printable bone/event/string is not an animation.
struct Spine {
    const uint8_t *p;
    size_t left;
    bool extras=false;
    std::vector<bool> audio;
    void skip(size_t n) { if (n>left) throw false; p+=n; left-=n; }
    uint32_t byte() { if (!left) throw false; --left; return *p++; }
    bool flag() { auto n=byte(); if (n>1) throw false; return n!=0; }
    uint32_t var() {
        uint32_t n=0;
        for (int shift=0;shift<=28;shift+=7) {
            auto v=byte();
            if (shift==28 && v>15) throw false;
            n|=(v&127)<<shift;
            if (v<128) return n;
        }
        throw false;
    }
    int count(int max=1000000) { auto n=var(); if (max<0 || n>(uint32_t)max) throw false; return int(n); }
    bool text() { int n=count(); if (n>1) skip(n-1); return n>1; }
    NSString *name() {
        int n=count(512)-1;
        if (n<=0) throw false;
        skip(n);
        NSString *s=[[NSString alloc] initWithBytes:p-n length:n encoding:NSUTF8StringEncoding];
        if (!s) throw false;
        return s;
    }
    void list() { for (int i=count();i;--i) var(); }
    void vertices(int n) {
        if (!flag()) { skip(8*n); return; }
        for (;n;--n) for (int j=count();j;--j) { var(); skip(12); }
    }
    void skin(bool first) {
        if (!first) { var(); for (int k=0;k<4;++k) list(); }
        for (int i=count();i;--i) {
            var();
            for (int j=count();j;--j) {
                var(); var();
                switch (byte()) {
                    case 0: var(); skip(32); break;
                    case 1: vertices(count()); if (extras) skip(4); break;
                    case 2: {
                        var(); skip(4); int n=count(); skip(8*n); skip(2*count()); vertices(n); var();
                        if (extras) { skip(2*count()); skip(8); } break;
                    }
                    case 3: var(); skip(4); var(); var(); flag(); if (extras) skip(8); break;
                    case 4: { flag(); flag(); int n=count(); vertices(n); skip(4*(n/3)); if (extras) skip(4); break; }
                    case 5: skip(12); if (extras) skip(4); break;
                    case 6: var(); vertices(count()); if (extras) skip(4); break;
                    default: throw false;
                }
            }
        }
    }
    void frames(int width) {
        for (int n=count();n;--n) {
            if (!width) { skip(4); var(); continue; }
            if (width<0) { skip(4); int k=count(); if (k) { var(); skip(4*k); } }
            else skip(width);
            if (n>1) { auto curve=byte(); if (curve==2) skip(16); else if (curve>2) throw false; }
        }
    }
    void timelines(std::initializer_list<int> widths) {
        for (int i=count();i;--i) {
            var();
            for (int j=count();j;--j) {
                auto type=byte();
                if (type>=widths.size()) throw false;
                frames(widths.begin()[type]);
            }
        }
    }
    void animation() {
        timelines({0,8,12}); timelines({8,12,12,12});
        for (int width:{15,20}) for (int i=count();i;--i) { var(); frames(width); }
        timelines({8,8,12});
        for (int i=count();i;--i) {
            var();
            for (int j=count();j;--j) {
                var();
                for (int k=count();k;--k) { var(); frames(-1); }
            }
        }
        for (int i=count();i;--i) { skip(4); for (int j=count();j;--j) { var(); var(); } }
        for (int i=count();i;--i) {
            skip(4); int event=count(int(audio.size())-1); var(); skip(4);
            if (flag()) text();
            if (audio[event]) skip(8);
        }
    }
    NSArray *read() {
        try {
            text();
            if (![name() hasPrefix:@"3.8."]) return nil;
            skip(16); extras=flag();
            if (extras) { skip(4); text(); text(); }
            for (int n=count();n;--n) text();
            int bones=count();
            for (int i=0;i<bones;++i) { text(); if (i) var(); skip(32); var(); flag(); if (extras) skip(4); }
            for (int n=count();n;--n) { text(); var(); skip(8); var(); var(); }
            for (int k=0;k<3;++k) for (int n=count();n;--n) {
                text(); var(); flag(); list(); var();
                if (k==2) { var(); var(); var(); skip(20); } else skip(k?42:12);
            }
            skin(true);
            for (int n=count();n;--n) skin(false);
            audio.resize(count(65535));
            for (size_t i=0;i<audio.size();++i) {
                var(); var(); skip(4); text(); audio[i]=text(); if (audio[i]) skip(8);
            }
            NSMutableArray *result=[NSMutableArray array];
            for (int n=count(4096);n;--n) { [result addObject:name()]; animation(); }
            return left ? nil : names(result);
        } catch (bool) { return nil; }
    }
};

NSDictionary *map(id obj) { return [obj isKindOfClass:NSDictionary.class] ? obj : nil; }
NSString *uuid(NSString *raw) {
    if (!clean(raw) || raw.length>80) return nil;
    NSArray *parts=[raw componentsSeparatedByString:@"@"];
    if (parts.count>2 || (parts.count==2 && [parts[1] rangeOfString:@"\\A[a-zA-Z0-9_-]{1,36}\\z"
        options:NSRegularExpressionSearch].location==NSNotFound)) return nil;
    NSString *value=parts.firstObject;
    if (value.length==22 || value.length==23) {
        const char *alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        NSUInteger first=value.length==22 ? 2 : 5;
        NSMutableString *hex=[[value substringToIndex:first] mutableCopy];
        for (NSUInteger i=first;i<value.length;i+=2) {
            unichar c=[value characterAtIndex:i], d=[value characterAtIndex:i+1];
            if (!c || !d || c>127 || d>127) return nil;
            auto a=strchr(alphabet,c), b=strchr(alphabet,d);
            if (!a || !b) return nil;
            [hex appendFormat:@"%03x",(unsigned)((a-alphabet)*64+(b-alphabet))];
        }
        value=hex;
    }
    if (value.length==32) {
        NSMutableString *full=value.mutableCopy;
        for (int offset:{20,16,12,8}) [full insertString:@"-" atIndex:offset];
        value=full;
    }
    NSString *key=[[NSUUID alloc] initWithUUIDString:value].UUIDString.lowercaseString;
    return parts.count==1 ? key : [key stringByAppendingFormat:@"@%@",parts.lastObject];
}
}

@implementation EEProjectAssets {
    NSMutableSet *_files, *_spine;
    NSMutableDictionary *_meta, *_motions, *_pages;
    NSMutableArray *_bindings;
    NSUInteger _identifierCount;
}
+ (BOOL)art:(NSString *)name {
    return [self nameOnly:name] || [@[@"atlas",@"skel",@"prefab",@"scene",@"fire",@"json"] containsObject:name.pathExtension.lowercaseString];
}
+ (BOOL)nameOnly:(NSString *)name {
    static NSSet *ext=[NSSet setWithArray:[@"png jpg jpeg gif bmp webp psd tga svg pvr ktx plist fbx obj gltf glb anim ttf otf wav mp3 ogg"
        componentsSeparatedByString:@" "]];
    return [ext containsObject:name.pathExtension.lowercaseString];
}
+ (NSString *)uuid:(NSString *)raw { return uuid(raw); }
- (instancetype)init {
    if (!(self=[super init])) return nil;
    _files=[NSMutableSet set]; _spine=[NSMutableSet set];
    _meta=[NSMutableDictionary dictionary]; _motions=[NSMutableDictionary dictionary]; _pages=[NSMutableDictionary dictionary];
    _bindings=[NSMutableArray array];
    return self;
}
- (void)found:(NSString *)path { if ([EEProjectAssets art:path]) [_files addObject:path]; }
- (BOOL)index:(NSString *)path data:(NSData *)data {
    NSString *ext=path.pathExtension.lowercaseString;
    [self found:path];
    if ([ext isEqual:@"skel"]) {
        Spine reader{(const uint8_t *)data.bytes,data.length,false,{}};
        _motions[path]=reader.read();
        return YES;
    }
    if ([ext isEqual:@"atlas"]) {
        NSMutableArray *values=[NSMutableArray array];
        NSString *body=[[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
        [body enumerateLinesUsingBlock:^(NSString *line,BOOL *stop){
            if (clean(line) && [line.lastPathComponent isEqual:line] && [EEProjectAssets nameOnly:line]) [values addObject:line];
            if (values.count>=64) *stop=YES;
        }];
        _pages[path.stringByDeletingPathExtension]=names(values);
        return YES;
    }
    BOOL meta=[ext isEqual:@"meta"];
    if (!meta && ![@[@"prefab",@"fire",@"scene",@"json"] containsObject:ext]) return NO;
    id parsed=[NSJSONSerialization JSONObjectWithData:data options:0 error:nullptr];
    NSDictionary *obj=map(parsed);
    if (meta) {
        NSString *target=path.stringByDeletingPathExtension;
        NSString *key=uuid(obj[@"uuid"]);
        if (!key || ![EEProjectAssets art:target] || _identifierCount>=4096) return YES;
        NSMutableOrderedSet *ids=[NSMutableOrderedSet orderedSetWithObject:key];
        for (id child in map(obj[@"subMetas"]).allValues) {
            if (_identifierCount+ids.count>=4096 || ids.count>=128) break;
            NSString *v=uuid(map(child)[@"uuid"]);
            if (v) [ids addObject:v];
        }
        _identifierCount+=ids.count;
        _meta[target]=ids.array;
        if ([obj[@"importer"] isEqual:@"spine-data"]) [_spine addObject:target];
        return YES;
    }
    if ([ext isEqual:@"json"]) {
        if (map(obj[@"animations"]) && map(obj[@"skeleton"])) {
            _motions[path]=names([obj[@"animations"] allKeys]);
            return YES;
        }
        return NO;
    }
    if (![parsed isKindOfClass:NSArray.class]) return NO;
    if (_bindings.count>=1024) return YES;
    NSArray *objects=parsed;
    for (id item in objects) {
        NSDictionary *component=map(item);
        NSNumber *idx=map(component[@"node"])[@"__id__"];
        if (![idx isKindOfClass:NSNumber.class] || idx.unsignedIntegerValue>=objects.count) continue;
        NSString *node=map(objects[idx.unsignedIntegerValue])[@"_name"], *kind=component[@"__type__"];
        if (!clean(node) || !clean(kind)) continue;
        for (NSString *field in component) {
            NSString *key=uuid(map(component[field])[@"__uuid__"]);
            if (key && clean(field)) [_bindings addObject:@[path,node,kind,field,key]];
            if (_bindings.count>=1024) return YES;
        }
    }
    return NO;
}
- (void)emit:(void (^)(NSString *,NSString *))hit {
    NSMutableDictionary *lookup=[NSMutableDictionary dictionary];
    NSMutableDictionary *extra=[NSMutableDictionary dictionary];
    for (NSString *path in _files) {
        for (NSString *key in _meta[path]) lookup[key]=lookup[key] ? (id)NSNull.null : path;
        NSArray *moves=_motions[path];
        if (moves.count && ([path.pathExtension.lowercaseString isEqual:@"skel"] || [_spine containsObject:path])) {
            NSString *pages=[_pages[path.stringByDeletingPathExtension] componentsJoinedByString:@"、"];
            extra[path]=[NSString stringWithFormat:@"动画 %@%@%@",[moves componentsJoinedByString:@"、"],
                pages.length ? @" · 图集 " : @"",pages ?: @""];
        }
        if (extra[path]) hit(path,extra[path]);
        for (NSString *key in _meta[path]) hit(path,[@"UUID " stringByAppendingString:key]);
    }
    for (NSArray *b in _bindings) {
        id target=lookup[b[4]];
        NSString *path=[target isKindOfClass:NSString.class] ? target : @"";
        hit(b[0],[NSString stringWithFormat:@"节点 %@ · %@.%@ · UUID %@ · %@ %@",b[1],b[2],b[3],b[4],
            path.length ? path : @"绑定目录内未唯一定位",extra[path] ?: @""]);
    }
}
@end

BOOL EETestProjectAssets(void) {
    NSString *code=uuid(@"c0JD31nh5Ab46K9oxiCaf5");
    if (!code || ![uuid([code stringByReplacingOccurrencesOfString:@"-" withString:@""]) isEqual:code] ||
        uuid(@"not-a-guid") || uuid([code stringByAppendingString:@"@.."])) return NO;
    EEProjectAssets *index=[EEProjectAssets new];
    auto put=^(NSString *key,id obj){ [index index:key data:[NSJSONSerialization dataWithJSONObject:obj options:0 error:nullptr]]; };
    put(@"demo.json.meta",@{@"uuid":code,@"importer":@"spine-data",@"extra":@"hidden"});
    put(@"demo.json",@{@"skeleton":@{},@"animations":@{@"Walk":@{}}});
    put(@"view.prefab",@[@{@"_name":@"Rocket"},@{@"node":@{@"__id__":@0},@"__type__":@"sp.Skeleton",
        @"_skeletonData":@{@"__uuid__":@"c0JD31nh5Ab46K9oxiCaf5"}}]);
    [index index:@"demo.atlas" data:[@"page.png\nsize: 10,10" dataUsingEncoding:NSUTF8StringEncoding]];
    NSMutableString *result=[NSMutableString string];
    [index emit:^(NSString *path,NSString *text){ [result appendFormat:@"%@ %@",path,text]; }];
    if (![result containsString:@"Rocket"] || ![result containsString:@"demo.json 动画 Walk"] ||
        ![result containsString:@"page.png"] || [result containsString:@"hidden"]) return NO;
    const uint8_t header[]={0,6,'3','.','8','.','1'}, animation[]={1,5,'J','u','m','p',0,0,0,0,0,0,0,0};
    NSMutableData *bytes=[NSMutableData dataWithBytes:header length:sizeof(header)];
    [bytes increaseLengthBy:26];
    [bytes appendBytes:animation length:sizeof(animation)];
    Spine valid{(const uint8_t *)bytes.bytes,bytes.length,false,{}};
    Spine truncated{(const uint8_t *)bytes.bytes,bytes.length-1,false,{}};
    return [valid.read() isEqual:@[@"Jump"]] && !truncated.read();
}
