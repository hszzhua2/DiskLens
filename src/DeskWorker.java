import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import net.sourceforge.docfetcher.model.Cancelable;
import net.sourceforge.docfetcher.model.index.IndexingConfig;
import net.sourceforge.docfetcher.model.index.IndexingReporter;
import net.sourceforge.docfetcher.model.parse.ParseService;
import net.sourceforge.docfetcher.util.AppUtil;
import org.apache.lucene.analysis.standard.StandardAnalyzer;
import org.apache.lucene.analysis.CharArraySet;
import org.apache.lucene.analysis.tokenattributes.CharTermAttribute;
import org.apache.lucene.document.*;
import org.apache.lucene.index.*;
import org.apache.lucene.search.*;
import org.apache.lucene.store.*;

public final class DeskWorker {
  static final int MAX=360000;
  static final StandardAnalyzer analyzer=new StandardAnalyzer(CharArraySet.EMPTY_SET);
  static final PrintStream out=System.out;
  static IndexingConfig config;
  static IndexWriter writer;
  static String decode(String s){return new String(Base64.getDecoder().decode(s),StandardCharsets.UTF_8);}
  static String encode(String s){return Base64.getEncoder().encodeToString(s.getBytes(StandardCharsets.UTF_8));}
  static String clean(String s){return s.replace('\0',' ').replaceAll("[\\x00-\\x08\\x0B\\x0C\\x0E-\\x1F]"," ").strip();}
  static String content(File f) throws Exception {
    String n=f.getName().toLowerCase(Locale.ROOT);
    if(!f.isFile()||f.length()>64L*1024*1024||!n.matches("(?s).+\\.(txt|md|csv|pdf|docx|xlsx|pptx|doc|xls|ppt|log|rst|tsv)"))throw new IOException();
    if (n.matches("(?s).+\\.(txt|md|csv|log|rst|tsv)")){
      try(Reader in=Files.newBufferedReader(f.toPath(),StandardCharsets.UTF_8)){
        StringBuilder b=new StringBuilder();
        char[] buf=new char[16384]; int k;
        while(b.length()<=MAX&&(k=in.read(buf))>0)b.append(buf,0,k);
        return clean(b.toString());
      }catch(java.nio.charset.MalformedInputException badEncoding){}
    }
    if(n.endsWith(".pdf")){
      StringBuilder buf=new StringBuilder();
      int[] page={0};
      new net.sourceforge.docfetcher.model.parse.PagingPdfParser(f,t -> {
        page[0]++;
        if(!t.isBlank())buf.append("【第 ").append(page[0]).append(" 页】").append(clean(t)).append("\n");
        return buf.length()>MAX;
      }).run();
      return buf.toString();
    }
    return clean(ParseService.parse(config,f,f.getName(),new net.sourceforge.docfetcher.model.Path(f),
      IndexingReporter.nullReporter,Cancelable.nullCancelable).getContent().toString());
  }
  // Candidate terms only. Verify the entire phrase in the stored body to exclude name-only matches.
  static void search(String q)throws Exception{
    String needle=q.toLowerCase(Locale.ROOT);
    if(needle.isBlank()||needle.length()>180)throw new IllegalArgumentException();
    BooleanQuery.Builder b=new BooleanQuery.Builder();
    int count=0;
    try(var ts=analyzer.tokenStream("body",needle)){
      var term=ts.addAttribute(CharTermAttribute.class); ts.reset();
      while(ts.incrementToken()&&count<16){
        String w=term.toString();
        if(w.codePoints().allMatch(x->Character.UnicodeScript.of(x)==Character.UnicodeScript.HAN)){
          b.add(new TermQuery(new Term("body",w)),BooleanClause.Occur.MUST);count++;
        }
      }
      ts.end();
    }
    Query query=count==0?new MatchAllDocsQuery():b.build();
    try(DirectoryReader reader=DirectoryReader.open(writer)){
      IndexSearcher searcher=new IndexSearcher(reader);
      ScoreDoc last=null;
      while(true){
        var hits=searcher.searchAfter(last,query,512).scoreDocs;
        if(hits.length==0)break;
        StringBuilder keys=new StringBuilder();
        for(var h:hits){
          var d=searcher.doc(h.doc);
          if(d.get("body").toLowerCase(Locale.ROOT).contains(needle))keys.append(d.get("id")).append(' ');
        }
        if(keys.length()>0)out.println("H\t"+keys);
        last=hits[hits.length-1];
        if(hits.length<512)break;
      }
    }
    out.println("OK");
  }
  static void rank(String q)throws Exception {
    String s=q.toLowerCase(Locale.ROOT).replaceAll("哪些|文件|文档|什么|是否|内容|多少|请问|主要|关于|找到|提到|根据|资料|进行|相关|总结|分析|需要|里面|列出|要求|如何|本文|这份|给我|整理|本机|磁盘|占用|空间|比较|名称|问题|详细|最大|情况|我的|所有|查找|请|吗|的|了|有|中|和|在|是|与|从|里|共|能", " ");
    BooleanQuery.Builder builder=new BooleanQuery.Builder();
    int n=0;
    for(String group:s.split("[^\\p{L}\\p{N}]+")){
      String previous="";
      try(var ts=analyzer.tokenStream("body",group)){
        var term=ts.addAttribute(CharTermAttribute.class); ts.reset();
        while(ts.incrementToken()){
          String w=term.toString();
          if(n<100&&w.length()>1){builder.add(new TermQuery(new Term("body",w)),BooleanClause.Occur.SHOULD);n++;}
          if(n<100&&previous.length()==1&&w.length()==1){builder.add(new PhraseQuery("body",previous,w),BooleanClause.Occur.SHOULD);n++;}
          previous=w;
        }
        ts.end();
      }
    }
    if(n>0){
      try(DirectoryReader reader=DirectoryReader.open(writer)){
        var searcher=new IndexSearcher(reader);
        var hits=searcher.search(builder.build(),3000).scoreDocs;
        StringBuilder keys=new StringBuilder();
        for(var h:hits)keys.append(searcher.doc(h.doc,Collections.singleton("id")).get("id")).append(' ');
        if(keys.length()>0)out.println("H\t"+keys);
      }
    }
    out.println("OK");
  }
  public static void main(String[] args)throws Exception{
    System.setOut(new PrintStream(OutputStream.nullOutputStream()));
    AppUtil.Const.autoInit();
    config=new IndexingConfig();
    config.setIndexFilenames(false);
    config.setTextExtensions(List.of("txt","md","csv","log","rst","tsv"));
    try(Directory dir=new NIOFSDirectory(Paths.get(args[0]));
        IndexWriter iw=new IndexWriter(dir,new IndexWriterConfig(analyzer).setRAMBufferSizeMB(32));
        BufferedReader input=new BufferedReader(new InputStreamReader(System.in,StandardCharsets.UTF_8))){
      writer=iw;
      String s;
      while((s=input.readLine())!=null){
        try{
          String[] a=s.split("\t",-1);
          switch(a[0]){
            case "Q": return;
            case "C": iw.commit();out.println("OK");break;
            case "X": iw.deleteAll();iw.commit();iw.deleteUnusedFiles();out.println("OK");break;
            case "S": search(decode(a[1]));break;
            case "R": rank(decode(a[1]));break;
            case "D": iw.deleteDocuments(new Term("id",a[1]));out.println("OK");break;
            case "P":
            case "I":
              String text=content(new File(decode(a[2])));
              boolean cut=text.length()>MAX;
              if(cut)text=text.substring(0,MAX);
              if(a[0].equals("P")){out.println((cut?"CUT":"OK")+"\t"+encode(text));break;}
              if(text.isBlank()){out.println("EMPTY");break;}
              Document doc=new Document();
              doc.add(new StringField("id",a[1],Field.Store.YES));
              doc.add(new TextField("body",text,Field.Store.YES));
              iw.updateDocument(new Term("id",a[1]),doc);
              out.println(cut?"CUT":"OK");break;
            default:out.println("ERR");
          }
        }catch(Throwable e){
          if(System.getenv("DISK_TEST")!=null)e.printStackTrace();
          out.println("ERR\t"+e.getClass().getSimpleName());
          if(e instanceof OutOfMemoryError)return;
        }
      }
    }
  }
}
