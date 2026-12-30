// Offline full-turn tests. Keys and network responses never leave the in-memory harness.
static NSData *packet(id json) {
    return [NSJSONSerialization dataWithJSONObject:json options:0 error:nil];
}
static NSData *answerPacket(NSString *text) {
    return packet(@{@"choices":@[@{@"message":@{@"content":text}}]});
}
static NSDictionary *fixtureConnection(NSString *name) {
    return @{@"provider":@"compatible",@"endpoint":[NSString stringWithFormat:@"https://%@.invalid/v1/chat/completions",name],
             @"model":name,@"name":name,@"efforts":@[@"fast",@"deep"],@"images":@"auto",
             @"instructionEffort":@"deep",@"chatEffort":@"fast"};
}
static NSString *ask(EEModel *model,NSString *purpose,BOOL picture) {
    __block BOOL done=NO;
    __block NSString *value=nil;
    model.requestPurpose=purpose;
    model.reviewQuestion=@"用户本轮问题";
    [model answer:@"用户本轮问题" application:@"私有应用名" jpeg:picture?fixtureJPEG():nil valid:^BOOL{ return YES; }
        completion:^(NSArray *answers,NSString *error){
            CHECK(!done);
            value=answers.firstObject;
            done=YES;
        }];
    waitFor(^BOOL{ return done; });
    CHECK(!model.requestPurpose && !model.reviewQuestion && !model.visionQuestion);
    return value;
}
static void checkAioaChat(EEModel *model, NSMutableDictionary *service) {
    NSDictionary *saved=EEModel.connections.lastObject;
    CHECK([saved[@"aioaStreaming"] isEqual:@YES] && [saved[@"aioaShowSummary"] isEqual:@NO]);
    service[@"aioaStreaming"]=@"true";
    CHECK(![EEModel saveConnection:service key:@"" error:nil]);
    service[@"aioaStreaming"]=@YES;
    service[@"aioaShowSummary"]=@YES;
    service[@"businessConsent"]=@YES;
    service[@"connectors"]=@[@"demo"];
    service[@"expert"]=@"expert_0123456789abcdef0123456789abcdef";
    CHECK([EEModel saveConnection:service key:@"" error:nil] && EEModel.businessEnabled);
    __block NSUInteger calls=0, previews=0;
    __block NSString *latest=nil, *summary=nil;
    NSString *delta=@"\uFEFFdata: {\"type\":\"response.reasoning_summary_text.delta\",\"delta\":\"公开摘要\"}\n\n"
        @"data: {\"type\":\"response.output_text.delta\",\"delta\":\"正文\"}\n\n";
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        CHECK([body[@"stream"] isEqual:@YES] && [[r valueForHTTPHeaderField:@"Accept"] isEqual:@"text/event-stream"]);
        calls++;
        if (calls<=2) {
            CHECK([body[@"connectors"] isEqual:service[@"connectors"]] && [body[@"expert"] isEqual:service[@"expert"]]);
            CHECK([body[@"include_events"] isEqual:@YES]);
        } else CHECK([body[@"connectors"] isEqual:@[]] && !body[@"expert"]);
        if (calls==3) CHECK(!body[@"include_events"]);
        return [(calls==4 ? delta : [delta stringByAppendingString:@"data: [DONE]\n\n"]) dataUsingEncoding:NSUTF8StringEncoding];
    }];
    void (^progress)(NSString *,NSString *)=^(NSString *text,NSString *note){
        CHECK(NSThread.isMainThread);
        previews++;
        latest=text;
        summary=note;
    };
    // Only a separate explicit grant can run tools on the next user turn.
    for (NSUInteger i=0;i<4;i++) {
        if (i<2) model.requestPurpose=@"business";
        if (i!=2) model.chatProgress=progress;
        NSUInteger before=previews;
        __block BOOL done=NO;
        [model plainChat:i ? @"追问" : @"查询" instructions:@"回答" valid:^BOOL{ return YES; }
            completion:^(NSString *text,NSString *error){
                CHECK(!done);
                if (i==3) CHECK(!text.length && error.length);
                else CHECK([text isEqual:@"正文"] && !error.length);
                done=YES;
            }];
        waitFor(^BOOL{ return done; });
        CHECK(!model.chatProgress && !model.requestPurpose && calls==i+1);
        if (i<2) CHECK(previews>before && [latest isEqual:@"正文"] && [summary isEqual:@"公开摘要"]);
        if (i==2) CHECK(before==previews);
    }
    CHECK(!ask(model,@"business",NO) && calls==4); // Never enable tools for an instruction.
    __weak EEModel *weak=model;
    __block NSUInteger cancelled=0;
    model.chatProgress=^(NSString *text,NSString *note){
        cancelled++;
        [weak cancel];
    };
    [model plainChat:@"取消" instructions:@"回答" valid:^BOOL{ return YES; }
        completion:^(NSString *text,NSString *error){ CHECK(NO); }];
    waitFor(^BOOL{ return cancelled>0; });
    CHECK(cancelled==1 && calls==5);

    // Only manual image turns can opt in to a picture preview. Server-side
    // business tools remain off, even with a saved expert and connectors.
    service[@"images"]=@"yes";
    CHECK([EEModel saveConnection:service key:@"" error:nil]);
    __block BOOL pictureDone=NO;
    NSUInteger beforePicture=previews;
    model.requestPurpose=@"attachmentOnly";
    model.chatProgress=progress;
    [model chat:@"看看图片" instructions:@"回答" images:@[fixtureJPEG()] valid:^BOOL{ return YES; }
        completion:^(NSString *text,NSString *error){
            CHECK([text isEqual:@"正文"] && !error.length && [summary isEqual:@"公开摘要"]);
            pictureDone=YES;
        }];
    waitFor(^BOOL{ return pictureDone; });
    CHECK(calls==6 && previews>beforePicture && !model.chatProgress);
    [EEModel testAPI:^NSData *(NSURLRequest *r){
        [EEModel testStatus:403];
        return [@"private gateway error" dataUsingEncoding:NSUTF8StringEncoding];
    }];
    __block BOOL denied=NO;
    [model plainChat:@"权限" instructions:@"检查" valid:^BOOL{ return YES; }
        completion:^(NSString *text,NSString *error){
            CHECK(!text.length && [error containsString:@"403"] && [error containsString:@"权限"] && ![error containsString:@"private"]);
            denied=YES;
        }];
    waitFor(^BOOL{ return denied; });

    service[@"aioaStreaming"]=@NO;
    CHECK([EEModel saveConnection:service key:@"" error:nil]);
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        CHECK([body[@"stream"] isEqual:@NO] && [body[@"include_events"] isEqual:@YES]);
        CHECK([body[@"connectors"] isEqual:@[]] && !body[@"expert"]);
        return packet(@{@"status":@"completed",@"output_text":@"完整正文",
            @"output":@[@{@"type":@"reasoning",@"text":@"private",
                          @"summary":@[@{@"type":@"summary_text",@"text":@"完整摘要"}]}]});
    }];
    __block BOOL done=NO;
    model.chatProgress=progress;
    model.requestPurpose=@"ordinary";
    [model plainChat:@"非流式" instructions:@"回答" valid:^BOOL{ return YES; }
        completion:^(NSString *text,NSString *error){
            CHECK([text isEqual:@"完整正文"] && !error.length && [latest isEqual:text] && [summary isEqual:@"完整摘要"]);
            done=YES;
        }];
    waitFor(^BOOL{ return done; });
}

static void checkCollaboration(EEModel *model) {
    CHECK([EEModel saveConnection:fixtureConnection(@"helper") key:@"helper-fixture" error:nil]);
    NSString *aux=EEModel.selectedProfile;
    CHECK([EEModel saveConnection:fixtureConnection(@"writer") key:@"writer-fixture" error:nil]);
    NSString *primary=EEModel.selectedProfile;
    CHECK(EEModel.currentEfforts.count==2 && ![EEModel.connections.description containsString:@"fixture"]);
    NSDictionary *reader=@{@"id":aux,@"model":@"eyes",@"consent":@YES,@"effort":@"fast"};
    NSDictionary *review=@{@"id":aux,@"model":@"editor",@"consent":@YES,@"includeImageDraft":@YES};
    NSDictionary *developer=@{@"id":aux,@"model":@"coder",@"consent":@YES,@"effort":@"deep"};
    NSDictionary *roles=@{@"vision":reader,@"review":review,@"team":developer};
    CHECK(![EEModel saveRoles:@{@"vision":@{@"id":aux}} error:nil]);
    CHECK([EEModel saveRoles:roles error:nil]);
    NSString *version=EEModel.collaborationIdentity;
    __block int n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        NSString *recipient=body[@"model"];
        id text=body[@"messages"][1][@"content"];
        if (++n==1) {
            CHECK([recipient isEqual:@"eyes"] && [r.URL.host isEqual:@"helper.invalid"]);
            CHECK([body[@"reasoning_effort"] isEqual:@"fast"] && [text isKindOfClass:NSArray.class]);
            checkImage(text[1][@"image_url"][@"url"]);
            CHECK(![body.description containsString:@"用户本轮问题"] && ![body.description containsString:@"私有应用名"]);
            return answerPacket(@"visual_marker");
        }
        if (n==3) {
            CHECK([recipient isEqual:@"editor"] && [r.URL.host isEqual:@"helper.invalid"]);
            CHECK([text containsString:@"用户本轮问题"] && [text containsString:@"first_draft"]);
            CHECK(![text containsString:@"visual_marker"] && ![text containsString:@"私有应用名"] && ![text containsString:@"base64"]);
            return answerPacket(@"review_note");
        }
        CHECK((n==2 || n==4) && [recipient isEqual:@"writer"] && [r.URL.host isEqual:@"writer.invalid"]);
        CHECK([text containsString:@"visual_marker"] && ![text containsString:@"base64"]);
        CHECK([body[@"reasoning_effort"] isEqual:@"deep"]);
        if (n==4) CHECK([text containsString:@"review_note"]);
        return answerPacket(n==2 ? @"{\"choices\":[\"first_draft\"]}" : @"{\"choices\":[\"revised\"]}");
    }];
    CHECK([ask(model,@"attachment",YES) isEqual:@"revised"] && n==4);
    CHECK([EEModel.selectedProfile isEqual:primary]);
    CHECK(EEModel.canAcceptPictures && EEModel.pictureRecipient.length>0);
    NSMutableDictionary *focused=reader.mutableCopy;
    focused[@"includeQuestion"]=@YES;
    CHECK([EEModel saveRoles:@{@"vision":focused} error:nil] && [EEModel.roleSettings[@"vision"][@"includeQuestion"] isEqual:@YES]);
    for (int i=0;i<4;++i) {
        n=0;
        [EEModel testAPI:^NSData *(NSURLRequest *r) {
            NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
            if (++n==1) {
                NSString *text=body[@"messages"][1][@"content"][0][@"text"];
                CHECK([body[@"model"] isEqual:@"eyes"] && [text containsString:@"用户本轮问题"]==(i==0));
                CHECK(![text containsString:@"私有应用名"] && ![text containsString:@"密码"] &&
                      ![text containsString:@"不可分享"] && ![text containsString:@"敏感链接"]);
                return answerPacket(@"visual_marker");
            }
            return answerPacket(@"{\"choices\":[\"focused\"]}");
        }];
        model.visionQuestion=i==1 ? @"密码" : i==2 ? @"不可分享" : i==3 ? @"敏感链接 https://example.org" : nil;
        CHECK([ask(model,i==2 ? @"attachmentOnly" : @"attachment",YES) isEqual:@"focused"] && n==2);
    }
    CHECK([EEModel saveRoles:@{@"vision":reader} error:nil]);
    for (NSNumber *failure in @[@408,@429,@502,@401]) {
        n=0;
        [EEModel testAPI:^NSData *(NSURLRequest *r) {
            ++n;
            NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
            if ([body[@"model"] isEqual:@"eyes"]) {
                [EEModel testStatus:failure.integerValue];
                return nil;
            }
            CHECK([body[@"model"] isEqual:@"writer"] && ![body.description containsString:@"base64"]);
            return answerPacket(@"{\"choices\":[\"original_writer\"]}");
        }];
        NSString *result=ask(model,@"screenshot",YES);
        BOOL retry=failure.integerValue!=401;
        CHECK(retry ? ([result isEqual:@"original_writer"] && n==2) : (!result && n==1));
        CHECK(!ask(model,@"attachment",YES) && n==(retry ? 3 : 2));
    }
    CHECK([EEModel saveRoles:roles error:nil]);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        ++n;
        if ([body[@"model"] isEqual:@"editor"]) { [EEModel testStatus:503]; return nil; }
        CHECK([body[@"model"] isEqual:@"writer"]);
        return answerPacket(@"{\"choices\":[\"draft\"]}");
    }];
    CHECK([ask(model,@"ordinary",NO) isEqual:@"draft"] && n==2);
    // No per-turn opt-in: no reviewer and no forwarding to another provider.
    CHECK([ask(model,nil,NO) isEqual:@"draft"] && n==3);
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        ++n;
        CHECK([r.URL.host isEqual:@"writer.invalid"]);
        return answerPacket(@"{\"choices\":[\"Cookie: sample\"]}");
    }];
    CHECK([ask(model,@"ordinary",NO) isEqual:@"Cookie: sample"] && n==4);
    // An independent reader must never silently select Pro for a Flash owner.
    NSMutableDictionary *flash=[@{@"name":@"Flash",@"provider":@"deepseek",
        @"endpoint":@"https://api.deepseek.com/chat/completions",@"model":@"deepseek-v4-flash"} mutableCopy];
    CHECK([EEModel saveConnection:flash key:@"offline-flash" error:nil]);
    flash[@"id"]=EEModel.selectedProfile;
    CHECK(EEModel.deepSeekWriting && [EEModel saveRoles:@{@"vision":reader} error:nil]);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        if (++n==1) {
            CHECK([body[@"model"] isEqual:@"eyes"]);
            return answerPacket(@"a visible button");
        }
        CHECK(n==2 && [body[@"model"] isEqual:@"deepseek-v4-flash"]);
        CHECK([body.description containsString:@"visible button"] && ![body.description containsString:@"base64"]);
        return answerPacket(@"{\"choices\":[\"ok\"]}");
    }];
    __block BOOL answered=NO;
    model.requestPurpose=@"attachment";
    [model answer:@"描述图中内容" application:@"" images:@[fixtureJPEG()] valid:^BOOL{ return YES; }
       completion:^(NSArray *rows,NSString *message) { CHECK([rows.firstObject isEqual:@"ok"]); answered=YES; }];
    waitFor(^BOOL{ return answered; });
    CHECK(n==2 && [EEModel saveRoles:@{} error:nil]);
    CHECK([EEModel saveRoles:@{@"primaryVisionOnly":@YES} error:nil]);
    CHECK(EEModel.primaryVisionOnly && !EEModel.deepSeekWriting && !EEModel.roleSettings[@"vision"]);
    CHECK(!([EEModel saveRoles:@{@"vision":reader,@"primaryVisionOnly":@YES} error:nil]));
    CHECK([EEModel saveRoles:@{} error:nil] && !EEModel.primaryVisionOnly && EEModel.deepSeekWriting);
    flash[@"images"]=@"no";
    CHECK([EEModel saveConnection:flash key:@"" error:nil] && !EEModel.deepSeekWriting);
    CHECK(!ask(model,@"attachment",YES) && n==2);
    CHECK([EEModel removeProfile:flash[@"id"]] && [EEModel selectProfile:primary]);
    // A directory can narrow the helper's capabilities without changing credentials.
    NSMutableDictionary *restricted=fixtureConnection(@"helper").mutableCopy;
    restricted[@"id"]=aux;
    restricted[@"catalog"]=@[@{@"id":@"eyes",@"images":@NO}];
    CHECK([EEModel saveConnection:restricted key:@"" error:nil] && [EEModel selectProfile:primary]);
    CHECK([EEModel.roleSettings[@"vision"][@"stale"] boolValue]);
    CHECK(!EEModel.canAcceptPictures && !EEModel.pictureRecipient.length);
    CHECK(!ask(model,@"attachment",YES) && n==2);
    CHECK([EEModel saveRoles:@{@"team":developer} error:nil]);
    CHECK(![version isEqual:EEModel.collaborationIdentity]);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        id text=body[@"messages"][1][@"content"];
        ++n;
        if ([text isKindOfClass:NSArray.class]) {
            [EEModel testStatus:n==4 ? 401 : 415];
            return nil;
        }
        CHECK(n==2);
        return answerPacket(@"{\"choices\":[\"text_only\"]}");
    }];
    CHECK([ask(model,@"screenshot",YES) isEqual:@"text_only"] && n==2);
    CHECK(!ask(model,@"attachment",YES) && n==3);
    CHECK(!ask(model,@"screenshot",YES) && n==4);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        ++n;
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        CHECK([body[@"model"] isEqual:@"coder"] && [body[@"reasoning_effort"] isEqual:@"deep"]);
        return answerPacket(@"module");
    }];
    __block BOOL done=NO;
    model.requestPurpose=@"team";
    [model chat:@"模块计划" instructions:@"离线规则" jpeg:nil valid:^BOOL{ return YES; }
        completion:^(NSString *reply,NSString *error){ CHECK([reply isEqual:@"module"]); done=YES; }];
    waitFor(^BOOL{ return done; });
    NSMutableDictionary *edit=fixtureConnection(@"helper").mutableCopy;
    edit[@"id"]=aux;
    CHECK([EEModel saveConnection:edit key:@"replaced-fixture" error:nil]);
    CHECK([EEModel selectProfile:primary] && [EEModel.roleSettings[@"team"][@"stale"] boolValue]);
    CHECK(!ask(model,@"team",NO) && n==1);
    CHECK([EEModel saveRoles:@{} error:nil]);
    CHECK(!EEModel.roleSettings.count);
    __block BOOL catalog=NO;
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r){
        CHECK(!r.HTTPBody && [r.HTTPMethod isEqual:@"GET"] && [r.URL.path isEqual:@"/v1/models"]);
        if (++n==1) return packet(@{@"data":@[@{@"id":@"writer"}],@"has_more":@YES,@"last_id":@"p+q/"});
        CHECK(n==2 && [r.URL.absoluteString containsString:@"after=p%2Bq%2F"]);
        return packet(@{@"data":@[@{@"id":@"writer"},@{@"id":@"writer2"}]});
    }];
    [EEModel fetchCatalog:fixtureConnection(@"writer") key:@"test-fixture" completion:^(NSArray *rows,NSString *message){
        CHECK(rows.count==2 && !message.length); catalog=YES;
    }];
    waitFor(^BOOL{ return catalog; });
    CHECK([EEModel.selectedProfile isEqual:primary] && n==2);
    CHECK([EEModel removeProfile:aux] && [EEModel removeProfile:primary]);
    NSMutableDictionary *service=[@{@"provider":@"aioa",@"name":@"service",@"model":@"",
        @"images":@"no",@"endpoint":@"https://service.invalid/v1/responses",
        @"efforts":@[@"small",@"large"],@"instructionEffort":@"small",@"manual":@2} mutableCopy];
    CHECK([EEModel saveConnection:service key:@"service-fixture" error:nil]);
    NSString *serviceID=EEModel.selectedProfile;
    CHECK(!EEModel.apiModel.length && !EEModel.canAcceptPictures);
    NSDictionary *emptyRole=@{@"id":serviceID,@"model":@"",@"consent":@YES};
    CHECK(![EEModel saveRoles:@{@"team":emptyRole} error:nil]);
    n=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r) {
        ++n;
        NSDictionary *body=[NSJSONSerialization JSONObjectWithData:r.HTTPBody options:0 error:nil];
        CHECK(!body[@"model"] && [body[@"reasoning"][@"effort"] isEqual:@"small"]);
        CHECK([body[@"connectors"] isEqual:@[]] && !body[@"expert"]);
        return packet(@{@"status":@"completed",@"output":@[@{@"type":@"message",@"role":@"assistant",
            @"content":@[@{@"type":@"output_text",@"text":@"{\"choices\":[\"default\"]}"}]}]});
    }];
    CHECK([ask(model,nil,NO) isEqual:@"default"] && n==1);
    service[@"id"]=serviceID;
    service[@"model"]=@"another";
    service[@"images"]=@"yes";
    service[@"instructionEffort"]=@"large";
    service[@"manual"]=@0;
    CHECK([EEModel saveConnection:service key:@"" error:nil] && EEModel.canAcceptPictures);
    NSDictionary *defaultSettings=[EEModel optionsForConnection:EEModel.connections.lastObject model:@""];
    CHECK([defaultSettings[@"images"] isEqual:@"no"] && [defaultSettings[@"manual"] isEqual:@2] &&
          [defaultSettings[@"instructionEffort"] isEqual:@"small"] && !defaultSettings[@"provider"]);
    [service addEntriesFromDictionary:defaultSettings];
    CHECK([EEModel saveConnection:service key:@"" error:nil] && !EEModel.canAcceptPictures);
    NSDictionary *other=[EEModel optionsForConnection:EEModel.connections.lastObject model:@"another"];
    CHECK([other[@"images"] isEqual:@"yes"] && [other[@"instructionEffort"] isEqual:@"large"]);
    checkAioaChat(model,service);
    CHECK([EEModel removeProfile:serviceID]);
    NSMutableDictionary *local=fixtureConnection(@"local").mutableCopy;
    local[@"endpoint"]=@"http://127.0.0.1:11434/v1";
    CHECK([EEModel saveConnection:local key:@"local-fixture" error:nil]);
    __block NSUInteger localCalls=0;
    [EEModel testAPI:^NSData *(NSURLRequest *r){
        ++localCalls;
        CHECK([r.URL.absoluteString isEqual:@"http://127.0.0.1:11434/v1/chat/completions"]);
        return answerPacket(@"{\"choices\":[\"local-ok\"]}");
    }];
    CHECK([ask(model,nil,NO) isEqual:@"local-ok"] && localCalls==1);
    local[@"id"]=EEModel.selectedProfile;
    local[@"endpoint"]=@"http://127.0.0.1:11435/v1";
    CHECK(![EEModel saveConnection:local key:@"" error:nil]);
    CHECK([EEModel removeProfile:local[@"id"]]);
    [EEModel useCodex];
    NSString *owner=EEModel.profileIdentity;
    CHECK([EEModel saveRoles:@{@"primaryVisionOnly":@YES} error:nil]);
    NSMutableDictionary *login=EEModel.connections.firstObject.mutableCopy;
    login[@"accountChanged"]=@YES;
    login[@"catalog"]=@[@{@"id":@"previous-account"}];
    CHECK([EEModel saveConnection:login key:@"" error:nil]);
    CHECK(![EEModel.profileIdentity isEqual:owner] && !EEModel.primaryVisionOnly &&
          !EEModel.connections.firstObject[@"catalog"] && !EEModel.connections.firstObject[@"accountChanged"]);
    [EEModel testAPI:nil];
    puts("Model manager, per-turn permissions, role revocation, directory and image fallback passed.");
}
