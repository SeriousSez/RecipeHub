// The IIS head is only valid for the initial route. Clear it on navigation,
// including failed or revoked pages, before displaying the next projection.
export function clearPublicHead(){
  const tags=document.head.querySelectorAll('[data-public]');
  if(tags.length) document.title='Recipe Hub';
  tags.forEach(node=>node.remove());
}

export function setPublicHead(path:string,title:string,description:string,noIndex=false,image?:string){
  clearPublicHead();
  const url=new URL(path,document.baseURI).href;
  document.title=title;
  const link=document.createElement('link');
  link.dataset['public']='';
  link.rel='canonical';
  link.href=url;
  document.head.appendChild(link);
  const fields:Record<string,string>={
    description, robots:noIndex?'noindex,nofollow':'index,follow',
    'og:title':title, 'og:url':url, 'og:description':description, 'og:type':'website'
  };
  if(image)fields['og:image']=image;
  for(const [name,value] of Object.entries(fields)){
    const tag=document.createElement('meta');
    tag.dataset['public']='';
    tag.setAttribute(name.startsWith('og:')?'property':'name',name);
    tag.content=value;
    document.head.appendChild(tag);
  }
}
