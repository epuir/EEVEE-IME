#pragma once
#include "Identity.h"
#include <memory>
#include <shellapi.h>
#include <commdlg.h>
#include <wincodec.h>
#pragma comment(lib,"windowscodecs.lib")
#pragma comment(lib,"shell32.lib")
#pragma comment(lib,"comdlg32.lib")

// Keep the preview and submitted pixels identical. The verified broker only
// receives random mapping IDs on Generate, never paths or clipboard access.
struct DraftPicture {
  static constexpr UINT edge=1920,fileLimit=20*1024*1024;
  HANDLE mapping=nullptr;
  DWORD* data=nullptr;
  wstring id;
  DraftPicture()=default;
  DraftPicture(const DraftPicture&)=delete;
  ~DraftPicture(){
    if(data)UnmapViewOfFile(data);
    if(mapping)CloseHandle(mapping);
  }
  void draw(HDC dc,RECT rect)const{
    BITMAPINFO info={};
    auto& b=info.bmiHeader;
    int w=int(data[0]),h=int(data[1]);
    b.biSize=sizeof(b);b.biWidth=w;b.biHeight=-h;b.biPlanes=1;b.biBitCount=32;
    int dx=rect.right-rect.left,dy=rect.bottom-rect.top;
    int x=max(1,min(dx,MulDiv(dy,w,h))),y=max(1,min(dy,MulDiv(dx,h,w)));
    int old=SetStretchBltMode(dc,COLORONCOLOR);
    StretchDIBits(dc,rect.left+(dx-x)/2,rect.top+(dy-y)/2,x,y,0,0,w,h,
      data+2,&info,DIB_RGB_COLORS,SRCCOPY);
    SetStretchBltMode(dc,old);
  }
  static bool dimensions(UINT w,UINT h){
    return w&&h&&w<=16384&&h<=16384&&w*h<=32000000;
  }
  bool snapshot(IWICImagingFactory* factory,IWICBitmapSource* source){
    UINT w=0,h=0;
    if(FAILED(source->GetSize(&w,&h))||!dimensions(w,h))return false;
    ComPtr<IWICBitmapScaler> scale;
    if(max(w,h)>edge){
      auto side=max(w,h);
      w=max(1,MulDiv(w,edge,side));h=max(1,MulDiv(h,edge,side));
      if(FAILED(factory->CreateBitmapScaler(&scale))||
         FAILED(scale->Initialize(source,w,h,WICBitmapInterpolationModeLinear)))return false;
      source=scale.Get();
    }
    ComPtr<IWICFormatConverter> convert;
    if(FAILED(factory->CreateFormatConverter(&convert))||
       FAILED(convert->Initialize(source,GUID_WICPixelFormat32bppPBGRA,WICBitmapDitherTypeNone,
                                  nullptr,0,WICBitmapPaletteTypeCustom)))return false;
    GUID guid={};wchar_t guidText[40];
    if(FAILED(CoCreateGuid(&guid))||!StringFromGUID2(guid,guidText,40))return false;
    for(wchar_t c:wstring(guidText))if(iswxdigit(c))id+=towlower(c);
    const auto name=L"Local\\EEVEE.Draft."+to_wstring(GetCurrentProcessId())+L"."+id;
    const DWORD size=w*h*4;
    mapping=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,size+8,name.c_str());
    if(!mapping||GetLastError()==ERROR_ALREADY_EXISTS)return false;
    data=static_cast<DWORD*>(MapViewOfFile(mapping,FILE_MAP_WRITE,0,0,size+8));
    if(!data)return false;
    data[0]=w;data[1]=h;
    if(FAILED(convert->CopyPixels(nullptr,w*4,size,reinterpret_cast<BYTE*>(data+2))))return false;
    for(DWORD i=2;i<2+w*h;++i){
      DWORD alpha=data[i]>>24;
      if(alpha!=255)data[i]+=0x01010101*(255-alpha);
    }
    return true;
  }
  bool decode(IWICImagingFactory* factory,BYTE* bytes,DWORD length){
    if(!bytes||length<8||length>fileLimit)return false;
    // Only built-in still image codecs. Never navigate paths inside a file.
    const GUID* codec=!memcmp(bytes,"\x89PNG\r\n\x1a\n",8)?&CLSID_WICPngDecoder:
      bytes[0]==0xff&&bytes[1]==0xd8?&CLSID_WICJpegDecoder:
      !memcmp(bytes,"BM",2)?&CLSID_WICBmpDecoder:!memcmp(bytes,"GIF8",4)?&CLSID_WICGifDecoder:nullptr;
    ComPtr<IWICStream> stream;ComPtr<IWICBitmapDecoder> decoder;ComPtr<IWICBitmapFrameDecode> frame;
    if(!codec||FAILED(factory->CreateStream(&stream))||FAILED(stream->InitializeFromMemory(bytes,length))||
       FAILED(CoCreateInstance(*codec,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&decoder)))||
       FAILED(decoder->Initialize(stream.Get(),WICDecodeMetadataCacheOnDemand))||
       FAILED(decoder->GetFrame(0,&frame)))return false;
    ComPtr<IWICMetadataQueryReader> meta;
    if(codec==&CLSID_WICJpegDecoder&&SUCCEEDED(frame->GetMetadataQueryReader(&meta))){
      PROPVARIANT v={};
      meta->GetMetadataByName(L"/app1/ifd/{ushort=274}",&v);
      UINT o=v.vt==VT_UI2?v.uiVal:0;
      PropVariantClear(&v);
      if(o>=2&&o<=8){
        const UINT flags[]={0,0,8,2,16,1|8,1,1|16,3};
        ComPtr<IWICBitmapFlipRotator> rotated;
        return SUCCEEDED(factory->CreateBitmapFlipRotator(&rotated))&&
          SUCCEEDED(rotated->Initialize(frame.Get(),WICBitmapTransformOptions(flags[o])))&&snapshot(factory,rotated.Get());
      }
    }
    return snapshot(factory,frame.Get());
  }
  bool file(IWICImagingFactory* factory,const wstring& path){
    if(path.size()<4||path[1]!=L':'||path[2]!=L'\\'||path.find(L':',2)!=wstring::npos)return false;
    HANDLE f=CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,
                         FILE_FLAG_SEQUENTIAL_SCAN|SECURITY_SQOS_PRESENT|SECURITY_IDENTIFICATION,nullptr);
    if(f==INVALID_HANDLE_VALUE)return false;
    struct Close{HANDLE h;~Close(){CloseHandle(h);}} close{f};
    LARGE_INTEGER size={};
    if(GetFileType(f)!=FILE_TYPE_DISK||!GetFileSizeEx(f,&size)||size.QuadPart<8||size.QuadPart>fileLimit)return false;
    vector<BYTE> buffer(size.LowPart);
    DWORD read=0;
    return ReadFile(f,buffer.data(),size.LowPart,&read,nullptr)&&read==size.LowPart&&decode(factory,buffer.data(),read);
  }
};

struct DraftPictures {
  static constexpr int limit=4,addButton=201,removeButton=202;
  vector<shared_ptr<DraftPicture>> items;
  bool empty()const{return items.empty();}
  wstring suffix()const{
    if(empty())return {};
    wstring result=L"\t@pics:";
    for(const auto& item:items)result+=item->id;
    return result;
  }
  static bool clipboardImage(){
    return IsClipboardFormatAvailable(CF_BITMAP)||IsClipboardFormatAvailable(CF_HDROP)||
      IsClipboardFormatAvailable(RegisterClipboardFormatW(L"PNG"))||IsClipboardFormatAvailable(RegisterClipboardFormatW(L"image/png"));
  }
  static bool pick(HWND owner,vector<wstring>& paths){
    vector<wchar_t> buffer(32768);
    OPENFILENAMEW ofn={sizeof(ofn)};
    ofn.hwndOwner=owner;ofn.lpstrFile=buffer.data();ofn.nMaxFile=DWORD(buffer.size());
    ofn.lpstrFilter=L"图片 (PNG、JPG、BMP、GIF)\0*.png;*.jpg;*.jpeg;*.bmp;*.gif\0";
    ofn.lpstrTitle=L"添加图片 · 最多 4 张";
    ofn.Flags=OFN_EXPLORER|OFN_ALLOWMULTISELECT|OFN_FILEMUSTEXIST|OFN_NOCHANGEDIR|OFN_DONTADDTORECENT|OFN_HIDEREADONLY;
    if(!GetOpenFileNameW(&ofn))return false;
    wstring first(buffer.data());
    auto p=buffer.data()+first.size()+1;
    if(!*p)paths.push_back(first);
    else while(*p&&paths.size()<=limit){paths.push_back(first+L"\\"+p);p+=wcslen(p)+1;}
    return true;
  }
  static constexpr auto tooMany=L"一次最多 4 张，请先移除部分图片";
  static constexpr auto invalid=L"请使用本地 PNG、JPG、BMP 或 GIF，每张 ≤20 MiB";
  bool add(vector<wstring> paths,HDROP drop,bool paste,wstring& error){
    error=invalid;
    if(items.size()>=limit){error=tooMany;return false;}
    ComPtr<IWICImagingFactory> factory;
    if(FAILED(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&factory))))return false;
    if(paste){
      if(!OpenClipboard(nullptr)){error=L"剪贴板正在使用，请重新粘贴";return false;}
      struct Lock{~Lock(){CloseClipboard();}} lock;
      drop=static_cast<HDROP>(GetClipboardData(CF_HDROP));
      if(!drop){
        auto item=make_shared<DraftPicture>();
        for(auto format:{L"PNG",L"image/png"}){
          auto handle=GetClipboardData(RegisterClipboardFormatW(format));
          if(!handle||GlobalSize(handle)>DraftPicture::fileLimit)continue;
          auto bytes=static_cast<BYTE*>(GlobalLock(handle));
          if(!bytes)continue;
          bool ok=item->decode(factory.Get(),bytes,DWORD(GlobalSize(handle)));
          GlobalUnlock(handle);
          if(ok){items.push_back(move(item));return true;}
          item=make_shared<DraftPicture>();
        }
        auto bitmap=static_cast<HBITMAP>(GetClipboardData(CF_BITMAP));
        BITMAP bm={};ComPtr<IWICBitmap> source;
        if(!bitmap||!GetObjectW(bitmap,sizeof(bm),&bm)||!DraftPicture::dimensions(bm.bmWidth,bm.bmHeight)||
           FAILED(factory->CreateBitmapFromHBITMAP(bitmap,nullptr,WICBitmapIgnoreAlpha,&source))||
           !item->snapshot(factory.Get(),source.Get()))return false;
        items.push_back(move(item));return true;
      }
      if(!dropPaths(drop,paths,error))return false;
    }else if(drop&&!dropPaths(drop,paths,error))return false;
    if(paths.empty())return false;
    if(paths.size()+items.size()>limit){error=tooMany;return false;}
    auto next=items;
    for(auto& path:paths){
      auto picture=make_shared<DraftPicture>();
      if(!picture->file(factory.Get(),path))return false;
      next.push_back(move(picture));
    }
    items.swap(next);
    return true;
  }
  static bool dropPaths(HDROP drop,vector<wstring>& paths,wstring& error){
    auto count=DragQueryFileW(drop,0xffffffff,nullptr,0);
    if(count>limit){error=tooMany;return false;}
    vector<wchar_t> path(32768);
    for(UINT i=0;i<count;i++){
      if(!DragQueryFileW(drop,i,path.data(),UINT(path.size())))return false;
      paths.emplace_back(path.data());
    }
    return count!=0;
  }
};
