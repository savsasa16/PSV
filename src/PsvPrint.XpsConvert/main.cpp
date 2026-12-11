#include <windows.h>
#include <xpsobjectmodel_1.h>
#include <cstdio>

// Use Windows XPS OM to deserialize OpenXPS and serialize legacy MSXPS.
int wmain(int argc, wchar_t** argv)
{
    if (argc != 3) return 2;
    HRESULT hr = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (FAILED(hr)) return 3;
    {
        IXpsOMObjectFactory1* factory = nullptr;
        hr = CoCreateInstance(__uuidof(XpsOMObjectFactory), nullptr, CLSCTX_INPROC_SERVER,
            IID_PPV_ARGS(&factory));
        IXpsOMPackage1* package = nullptr;
        if (SUCCEEDED(hr)) hr = factory->CreatePackageFromFile1(argv[1], FALSE, &package);
        if (SUCCEEDED(hr)) hr = package->WriteToFile1(argv[2], nullptr,
            FILE_ATTRIBUTE_NORMAL, FALSE, XPS_DOCUMENT_TYPE_XPS);
        if (package) package->Release();
        if (factory) factory->Release();
    }
    CoUninitialize();
    if (FAILED(hr)) { fwprintf(stderr, L"Windows XPS conversion failed: HRESULT 0x%08lX", static_cast<unsigned long>(hr)); return 1; }
    return 0;
}
