// Included by EEProvider.m. Keep JSON and SSE on the same output whitelist.
static const NSUInteger EEEventLimit=1024*1024;
static const NSUInteger EESummaryLimit=128*1024;

static NSUInteger partNumber(id value) {
    if (!value) return 0;
    if (![value isKindOfClass:NSNumber.class] || boolean(value) ||
        [value doubleValue]<0 || [value doubleValue]>UINT32_MAX ||
        [value doubleValue]!=[value unsignedIntValue]) return NSNotFound;
    return [value unsignedIntValue];
}

// A delta extends one slot. Full snapshots (part.done, item.done, completed)
// replace that slot, rather than duplicating its earlier incremental text.
@interface EEAioaParts : NSObject
- (BOOL)write:(NSString *)text output:(NSUInteger)output part:(NSUInteger)part
       append:(BOOL)append limit:(NSUInteger)limit;
- (void)takeSummary:(NSDictionary *)item index:(NSUInteger)index;
- (NSString *)joined:(NSString *)separator;
@end

@implementation EEAioaParts {
    NSMutableDictionary<NSNumber *, NSMutableString *> *_parts;
    NSUInteger _size;
}
- (BOOL)write:(NSString *)text output:(NSUInteger)output part:(NSUInteger)part
       append:(BOOL)append limit:(NSUInteger)limit {
    if (!text || output==NSNotFound || part==NSNotFound) return NO;
    if (!_parts) _parts=[NSMutableDictionary dictionary];
    NSNumber *key=@(((uint64_t)output<<32) | part);
    NSMutableString *slot=_parts[key];
    if (!slot && _parts.count>=512) return NO;
    NSUInteger size=_size-(append ? 0 : slot.length)+text.length;
    if (size>limit) return NO;
    if (slot && append) [slot appendString:text];
    else _parts[key]=text.mutableCopy;
    _size=size;
    return YES;
}
- (void)takeSummary:(NSDictionary *)item index:(NSUInteger)index {
    if (![item[@"type"] isEqual:@"reasoning"] || present(item[@"error"])) return;
    NSArray *parts=list(item[@"summary"]);
    for (NSUInteger i=0;i<MIN(parts.count,512u);i++) {
        NSDictionary *part=object(parts[i]);
        if ([part[@"type"] isEqual:@"summary_text"])
            [self write:string(part[@"text"]) output:index part:i append:NO limit:EESummaryLimit];
    }
}
- (NSString *)joined:(NSString *)separator {
    if (!_size) return @"";
    NSArray *keys=[_parts.allKeys sortedArrayUsingSelector:@selector(compare:)];
    return [[_parts objectsForKeys:keys notFoundMarker:[NSMutableString string]] componentsJoinedByString:separator];
}
@end

static NSString *visibleText(NSString *value) {
    if (!value.length) return @"";
    // Strip whole or unfinished legacy reasoning blocks. Never reveal an
    // inner block when a gateway sends malformed or nested markers.
    if ([value rangeOfString:@"<think" options:NSCaseInsensitiveSearch].location!=NSNotFound) {
        NSMutableString *visible=[NSMutableString string];
        NSUInteger start=0, depth=0;
        NSRegularExpression *tags=[NSRegularExpression regularExpressionWithPattern:@"(?i)</?think\\b[^>]*>" options:0 error:NULL];
        for (NSTextCheckingResult *tag in [tags matchesInString:value options:0 range:NSMakeRange(0,value.length)]) {
            if ([value characterAtIndex:tag.range.location+1]=='/') {
                if (!depth) return nil;
                depth--;
            } else {
                if (!depth) [visible appendString:[value substringWithRange:NSMakeRange(start,tag.range.location-start)]];
                depth++;
            }
            start=NSMaxRange(tag.range);
        }
        if (!depth) [visible appendString:[value substringFromIndex:start]];
        value=visible.copy;
    }
    if (matches(value,@"(?i)</?think\\b|[\\x00-\\x08\\x0B\\x0C\\x0E-\\x1F\\x7F-\\x9F]")) return nil;
    return value;
}
static NSString *visibleSummary(EEAioaParts *parts) {
    NSString *summary=visibleText([parts joined:@"\n\n"]);
    if (!summary.length || [summary containsString:@"[[EEVEE_"]) return @"";
    return [summary stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
}

static NSDictionary *completeResponse(NSDictionary *root,NSString *deltas,EEAioaParts *summaries) {
    if (!root || present(root[@"error"]) || (root[@"role"] && ![root[@"role"] isEqual:@"assistant"])) return nil;
    BOOL limited=[root[@"status"] isEqual:@"incomplete"] &&
        [object(root[@"incomplete_details"])[@"reason"] isEqual:@"max_output_tokens"];
    if (!limited && (![root[@"status"] isEqual:@"completed"] || present(root[@"incomplete_details"]))) return nil;
    NSString *final=responsesText(root,limited);
    if (!final || (root[@"output_text"] && !string(root[@"output_text"]))) return nil;
    NSString *answer=visibleText(final.length || root[@"output_text"] ? final : deltas);
    if (!answer.length || [answer lengthOfBytesUsingEncoding:NSUTF8StringEncoding]>EEEventLimit) return nil;
    NSDictionary *choice=@{@"finish_reason":limited ? @"length" : @"stop",
        @"message":@{@"role":@"assistant",@"content":answer}};
    if (summaries && !limited) {
        NSArray *output=list(root[@"output"]);
        for (NSUInteger i=0;i<output.count;i++) [summaries takeSummary:object(output[i]) index:i];
        NSString *summary=visibleSummary(summaries);
        if (summary.length) return @{@"choices":@[choice],@"summary":summary};
    }
    return @{@"choices":@[choice]};
}

@implementation EEAioaStream {
    EEAioaParts *_answers, *_summaries;
    NSMutableData *_line;
    NSMutableString *_frame;
    NSString *_event, *_receipt;
    NSUInteger _received, _nextPart;
    NSTimeInterval _nextPreview;
    BOOL _failed, _afterCR, _firstLine;
}
- (instancetype)initWithSummary:(BOOL)summary receipt:(NSString *)receipt {
    if ((self=[super init])) {
        _answers=[EEAioaParts new];
        if (summary) _summaries=[EEAioaParts new];
        _line=[NSMutableData data];
        _frame=[NSMutableString string];
        _firstLine=YES;
        _receipt=receipt.copy;
    }
    return self;
}
- (void)publish {
    if (!_preview || _receipt) return; // A polled reply must match the original receipt before display.
    NSTimeInterval now=NSProcessInfo.processInfo.systemUptime;
    if (now<_nextPreview) return;
    _nextPreview=now+0.085;
    NSString *text=[visibleText([_answers joined:@""]) stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    NSString *summary=visibleSummary(_summaries);
    if ([text hasPrefix:@"<"] || [text hasPrefix:@"["] || [text hasPrefix:@"{"] ||
        [text containsString:@"[[EEVEE_"]) text=nil;
    if (text.length || summary.length) _preview(text ?: @"",summary);
}
- (BOOL)complete:(NSDictionary *)terminal {
    if (_receipt && terminal[@"id"] && ![_receipt isEqual:terminal[@"id"]]) return NO;
    _result=completeResponse(terminal,[_answers joined:@""],_summaries);
    return _result!=nil;
}
- (BOOL)dispatchFrame {
    NSString *kind=_event ?: @"";
    _event=nil;
    if ([@[@"error",@"response.failed",@"response.cancelled",@"response.refusal.delta",
           @"response.refusal.done"] containsObject:kind]) return NO;
    if (!_frame.length) return ![kind isEqual:@"response.incomplete"];
    NSString *data=_frame.copy;
    [_frame setString:@""];
    if ([data isEqual:@"[DONE]"]) return ![kind isEqual:@"response.incomplete"] &&
        [self complete:@{@"status":@"completed"}];
    NSDictionary *event=decode([data dataUsingEncoding:NSUTF8StringEncoding]);
    if (!event || hasToolsOrRefusal(event) || [@[@"failed",@"cancelled"] containsObject:event[@"status"] ?: @""]) return NO;
    NSString *type=string(event[@"type"]);
    if (event[@"type"] && !type) return NO;
    if (!kind.length || [kind isEqual:@"message"]) kind=type ?: @"";
    else if (type && ![type isEqual:kind]) return NO;
    if ([@[@"error",@"response.failed",@"response.cancelled",@"response.refusal.delta",
           @"response.refusal.done"] containsObject:kind]) return NO;
    if (event[@"role"] && ![event[@"role"] isEqual:@"assistant"]) return YES;
    if (_receipt && event[@"response_id"] && ![_receipt isEqual:event[@"response_id"]]) return NO;

    if ([kind isEqual:@"response.completed"] || [kind isEqual:@"response.incomplete"] ||
        [event[@"status"] isEqual:@"incomplete"]) {
        NSDictionary *reply=event[@"response"] ? object(event[@"response"]) : event;
        if (!reply) return NO;
        NSString *expected=[kind isEqual:@"response.completed"] ? @"completed" : @"incomplete";
        if (reply[@"status"] && ![expected isEqual:reply[@"status"]]) return NO;
        NSMutableDictionary *terminal=reply.mutableCopy;
        terminal[@"status"]=expected;
        return [self complete:terminal];
    }
    NSUInteger output=partNumber(event[@"output_index"]);
    NSUInteger part=event[@"content_index"] ? partNumber(event[@"content_index"]) : _nextPart;
    NSString *text=nil;
    BOOL snapshot=NO, limited=NO;
    if ([kind isEqual:@"response.output_text.delta"] || [kind isEqual:@"delta"] ||
        [kind isEqual:@"text_delta"] || (!kind.length && string(event[@"delta"]))) {
        NSDictionary *delta=object(event[@"delta"]);
        if (hasToolsOrRefusal(delta)) return NO;
        if ((delta[@"role"] && ![delta[@"role"] isEqual:@"assistant"]) ||
            (delta[@"type"] && ![@[@"text",@"output_text",@"text_delta"] containsObject:delta[@"type"]])) return YES;
        text=string(event[@"delta"]) ?: string(event[@"text"]) ?: string(delta[@"content"]);
    } else if ([kind isEqual:@"response.output_text.done"]) {
        if (!event[@"content_index"] && !event[@"output_index"]) _nextPart++;
        if (!event[@"text"]) return YES;
        text=string(event[@"text"]);
        snapshot=YES;
    } else if (!kind.length && list(event[@"choices"]).count) {
        NSDictionary *choice=object(list(event[@"choices"]).firstObject);
        NSDictionary *delta=object(choice[@"delta"]);
        id reason=choice[@"finish_reason"];
        limited=[reason isEqual:@"length"];
        if (!choice || hasToolsOrRefusal(delta) || (delta[@"role"] && ![delta[@"role"] isEqual:@"assistant"]) ||
            (present(reason) && ![reason isEqual:@"stop"] && !limited)) return NO;
        text=string(delta[@"content"]) ?: @"";
    } else {
        NSUInteger index=partNumber(event[@"summary_index"]);
        if ([kind isEqual:@"response.output_item.done"]) {
            NSDictionary *item=object(event[@"item"]);
            if ([item[@"type"] isEqual:@"refusal"] || present(item[@"error"]) || hasToolsOrRefusal(item)) return NO;
            [_summaries takeSummary:item index:output];
        } else if ([kind isEqual:@"response.reasoning_summary_text.delta"] ||
                   [kind isEqual:@"response.reasoning_summary_text.done"]) {
            BOOL add=[kind hasSuffix:@".delta"];
            [_summaries write:string(event[add ? @"delta" : @"text"]) output:output part:index
                append:add limit:EESummaryLimit];
        } else if ([kind isEqual:@"response.reasoning_summary_part.added"] ||
                   [kind isEqual:@"response.reasoning_summary_part.done"]) {
            NSDictionary *row=object(event[@"part"]);
            if ([row[@"type"] isEqual:@"summary_text"])
                [_summaries write:string(row[@"text"]) output:output part:index append:NO limit:EESummaryLimit];
        } else return YES; // Ignore raw reasoning, tools, annotations and all unrecognized events.
        if (_summaries) [self publish];
        return YES;
    }
    if (![_answers write:text output:output part:part append:!snapshot limit:EEEventLimit]) return NO;
    if (limited) return [self complete:@{@"status":@"incomplete",@"incomplete_details":@{@"reason":@"max_output_tokens"}}];
    [self publish];
    return YES;
}
- (BOOL)consumeLine {
    NSString *line=[[NSString alloc] initWithData:_line encoding:NSUTF8StringEncoding];
    [_line setLength:0];
    if (!line) return NO;
    if (_firstLine && [line hasPrefix:@"\uFEFF"]) line=[line substringFromIndex:1];
    _firstLine=NO;
    if (!line.length) return [self dispatchFrame];
    if ([line hasPrefix:@"event:"]) {
        if (_frame.length && ![self dispatchFrame]) return NO;
        _event=[[line substringFromIndex:6] stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
    } else if ([line hasPrefix:@"data:"]) {
        NSString *data=[[line substringFromIndex:5] stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
        // Accept gateways that omit the blank separator between complete rows.
        if ([_frame hasSuffix:@"}"] && ([data hasPrefix:@"{"] || [data isEqual:@"[DONE]"]) &&
            ![self dispatchFrame]) return NO;
        if (_frame.length+data.length+1>EEEventLimit) return NO;
        if (_frame.length) [_frame appendString:@"\n"];
        [_frame appendString:data];
    }
    return YES;
}
- (BOOL)appendData:(NSData *)data {
    if (_failed || data.length>16*EEEventLimit-_received) { _failed=YES; return NO; }
    _received+=data.length;
    const uint8_t *bytes=data.bytes;
    NSUInteger start=0;
    for (NSUInteger i=0;i<data.length && !_result;i++) {
        uint8_t c=bytes[i];
        if (_afterCR) {
            _afterCR=NO;
            if (c=='\n') { start=i+1; continue; }
        }
        if (c!='\n' && c!='\r') continue;
        if (i-start>EEEventLimit-_line.length) { _failed=YES; return NO; }
        [_line appendBytes:bytes+start length:i-start];
        @autoreleasepool {
            if (![self consumeLine]) { _failed=YES; return NO; }
        }
        start=i+1;
        _afterCR=c=='\r';
    }
    if (!_result && start<data.length) {
        if (data.length-start>EEEventLimit-_line.length) { _failed=YES; return NO; }
        [_line appendBytes:bytes+start length:data.length-start];
    }
    return YES;
}
- (BOOL)finish {
    if (_failed) return NO;
    if (!_result && _line.length && ![self consumeLine]) return NO;
    if (!_result && _frame.length && ![self dispatchFrame]) return NO;
    return _result!=nil;
}
@end
